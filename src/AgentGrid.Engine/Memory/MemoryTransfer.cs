// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Memory;

/// <summary>Transfers closed memory stores in a bounded, integrity checked envelope.</summary>
internal static class MemoryTransfer
{
    /// <summary>Leaves ample room for base64 encoding and task state in a four MiB peer frame.</summary>
    internal const int MaxSnapshotBytes = 1024 * 1024;

    /// <summary>Identifies this envelope version.</summary>
    private const int Signature = 0x314D4741;

    /// <summary>Bounds directory and file metadata.</summary>
    private const int MaxEntries = 4096;

    /// <summary>Reserves space for entry framing and the digest.</summary>
    private const int EntryOverheadBytes = 64;

    /// <summary>Length of a SHA256 digest.</summary>
    private const int DigestBytes = 32;

    /// <summary>Minimum envelope containing a signature and digest.</summary>
    private const int MinimumSnapshotBytes = sizeof(int) + DigestBytes;

    /// <summary>Maximum portable entry path length.</summary>
    private const int MaxPathLength = 1024;

    /// <summary>Captures a closed directory, rejecting links and oversized stores.</summary>
    /// <param name="directory">The closed store directory.</param>
    /// <returns>The bounded envelope.</returns>
    /// <exception cref="InvalidDataException">The store contains unsafe or excessive entries.</exception>
    internal static byte[] Capture(string directory)
    {
        var root = AgentGrid.Core.Security.StoragePath.FullName(directory);
        CheckAncestors(root);
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output, Encoding.UTF8, true);
        writer.Write(Signature);
        var pending = new Queue<string>();
        pending.Enqueue(root);
        var count = 0;
        while (pending.TryDequeue(out var current))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(current).Order(StringComparer.Ordinal))
            {
                count++;
                if (count > MaxEntries)
                {
                    throw new InvalidDataException("The memory store contains too many entries.");
                }

                CaptureEntry(root, entry, writer, pending);
            }
        }

        writer.Write(SHA256.HashData(output.GetBuffer().AsSpan(0, (int)output.Length)));
        return output.ToArray();
    }

    /// <summary>Restores into a new directory by publishing a fully validated staging directory.</summary>
    /// <param name="directory">A destination which must not exist.</param>
    /// <param name="snapshot">The captured envelope.</param>
    /// <exception cref="InvalidDataException">The envelope is damaged, malformed, oversized, or unsafe.</exception>
    /// <exception cref="IOException">The destination exists or has no parent.</exception>
    internal static void Restore(string directory, byte[] snapshot)
    {
        ValidateSnapshot(snapshot);
        var target = AgentGrid.Core.Security.StoragePath.FullName(directory);
        var parent = Path.GetDirectoryName(target) ?? throw new IOException("The memory destination has no parent.");
        CheckAncestors(parent);
        var receipt = $"{target}.transfer";
        if (Path.Exists(target))
        {
            CheckAncestors(target);
            if (File.Exists(receipt) && CryptographicOperations.FixedTimeEquals(PrivateFile.Read(receipt), SHA256.HashData(snapshot)))
            {
                return;
            }

            throw new IOException("The memory destination already exists.");
        }

        var staging = Path.Combine(parent, $".memory-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(staging);
        try
        {
            RestoreEntries(staging, snapshot);
            CheckAncestors(parent);

            // The receipt precedes publication, so replay after a crash never replaces a live store.
            PrivateFile.Write(receipt, SHA256.HashData(snapshot));
            Directory.Move(staging, target);
        }
        catch (Exception exception) when (exception is EndOfStreamException or FormatException or DecoderFallbackException or ArgumentException)
        {
            throw new InvalidDataException("The memory snapshot is malformed.", exception);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, true);
            }
        }
    }

    /// <summary>Writes a single bounded store entry.</summary>
    /// <param name="root">The store root.</param>
    /// <param name="entry">The entry to capture.</param>
    /// <param name="writer">The envelope writer.</param>
    /// <param name="pending">Directories awaiting capture.</param>
    /// <exception cref="InvalidDataException">The entry is a link or exceeds the envelope limit.</exception>
    /// <exception cref="IOException">The file changed during capture.</exception>
    private static void CaptureEntry(string root, string entry, BinaryWriter writer, Queue<string> pending)
    {
        var attributes = File.GetAttributes(entry);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("Memory stores cannot contain links.");
        }

        var path = Path.GetRelativePath(root, entry).Replace('\\', '/');
        ValidatePath(path);
        var isDirectory = (attributes & FileAttributes.Directory) != 0;
        var size = isDirectory ? 0 : new FileInfo(entry).Length;
        if (size > MaxSnapshotBytes || writer.BaseStream.Length + Encoding.UTF8.GetByteCount(path) + size + EntryOverheadBytes > MaxSnapshotBytes)
        {
            throw new InvalidDataException("The memory snapshot is too large.");
        }

        writer.Write(isDirectory);
        writer.Write(path);
        writer.Write((int)size);
        if (isDirectory)
        {
            pending.Enqueue(entry);
            return;
        }

        using var file = new FileStream(entry, FileMode.Open, FileAccess.Read, FileShare.Read);
        var bytes = new byte[(int)size];
        file.ReadExactly(bytes);
        if (file.ReadByte() != -1)
        {
            throw new IOException("The memory store changed during capture.");
        }

        writer.Write(bytes);
    }

    /// <summary>Checks envelope bounds and integrity before creating a destination.</summary>
    /// <param name="snapshot">The captured envelope.</param>
    /// <exception cref="InvalidDataException">The envelope is damaged or oversized.</exception>
    private static void ValidateSnapshot(byte[] snapshot)
    {
        if (snapshot is null || (snapshot.Length is < MinimumSnapshotBytes or > MaxSnapshotBytes)
            || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(snapshot.AsSpan(0, snapshot.Length - DigestBytes)), snapshot.AsSpan(snapshot.Length - DigestBytes)))
        {
            throw new InvalidDataException("The memory snapshot is damaged or too large.");
        }
    }

    /// <summary>Unpacks validated envelope entries into the private staging directory.</summary>
    /// <param name="staging">The staging directory.</param>
    /// <param name="snapshot">The captured envelope.</param>
    /// <exception cref="InvalidDataException">The envelope version or entry metadata is invalid.</exception>
    private static void RestoreEntries(string staging, byte[] snapshot)
    {
        using var input = new MemoryStream(snapshot, 0, snapshot.Length - DigestBytes, false);
        using var reader = new BinaryReader(input, new UTF8Encoding(false, true));
        if (reader.ReadInt32() != Signature)
        {
            throw new InvalidDataException("Unknown memory snapshot version.");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (input.Position < input.Length)
        {
            var kind = reader.ReadByte();
            var path = reader.ReadString();
            ValidatePath(path);
            var size = reader.ReadInt32();
            ValidateEntry(kind, size, input.Length - input.Position, path, names);
            var destination = Path.Combine(staging, path.Replace('/', Path.DirectorySeparatorChar));
            if (kind == 1)
            {
                _ = Directory.CreateDirectory(destination);
            }
            else
            {
                _ = Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                using var file = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                file.Write(reader.ReadBytes(size));
                file.Flush(flushToDisk: true);
            }
        }
    }

    /// <summary>Checks the metadata and uniqueness of one entry.</summary>
    /// <param name="kind">The entry kind.</param>
    /// <param name="size">The payload length.</param>
    /// <param name="remaining">The remaining envelope bytes.</param>
    /// <param name="path">The relative entry path.</param>
    /// <param name="names">Paths already encountered.</param>
    /// <exception cref="InvalidDataException">The entry metadata is invalid.</exception>
    private static void ValidateEntry(byte kind, int size, long remaining, string path, HashSet<string> names)
    {
        if (kind > 1 || size < 0 || size > remaining || (kind == 1 && size != 0) || !names.Add(path) || names.Count > MaxEntries)
        {
            throw new InvalidDataException("Invalid memory snapshot entry.");
        }
    }

    /// <summary>Rejects nonportable names, traversal, alternate streams, and rooted paths.</summary>
    /// <param name="path">The relative entry path.</param>
    /// <exception cref="InvalidDataException">The path is unsafe.</exception>
    private static void ValidatePath(string path)
    {
        if (path.Length is 0 or > MaxPathLength)
        {
            throw new InvalidDataException("Unsafe memory snapshot path.");
        }

        foreach (var part in path.Split('/'))
        {
            if (IsUnsafePathPart(part))
            {
                throw new InvalidDataException("Unsafe memory snapshot path.");
            }
        }
    }

    /// <summary>Checks portable path component restrictions.</summary>
    /// <param name="part">The component to inspect.</param>
    /// <returns>Whether the component is unsafe.</returns>
    private static bool IsUnsafePathPart(string part)
    {
        if (part.Length == 0 || (part is "." or "..") || part.EndsWith('.') || part.EndsWith(' ') || IsDeviceName(part))
        {
            return true;
        }

        foreach (var character in part)
        {
            if (character < ' ' || "\\:<>\"|?*".Contains(character))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Rejects Windows device aliases even when a snapshot is captured on another platform.</summary>
    /// <param name="name">The path component.</param>
    /// <returns>Whether the component names a Windows device.</returns>
    private static bool IsDeviceName(string name)
    {
        var stem = name.Split('.')[0];
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
            || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && stem[3] is >= '1' and <= '9');
    }

    /// <summary>Rejects links in a directory and each of its existing ancestors.</summary>
    /// <param name="path">The directory path.</param>
    /// <exception cref="InvalidDataException">An ancestor is a link.</exception>
    private static void CheckAncestors(string path)
    {
        for (var current = new DirectoryInfo(path); current is not null; current = current.Parent)
        {
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Memory directories cannot traverse links.");
            }
        }
    }
}
