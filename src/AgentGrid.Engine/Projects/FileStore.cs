// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>Keeps files that other hosts and masters send, under the hash of their content.</summary>
/// <param name="folder">The folder of the store.</param>
/// <param name="timeProvider">Tells how old a file is.</param>
internal sealed class FileStore(string folder, TimeProvider timeProvider)
{
    /// <summary>The largest file to accept.</summary>
    private const long MaxFile = 2L * 1024 * 1024 * 1024;

    /// <summary>The digits of a hash.</summary>
    private const int HashLength = SHA256.HashSizeInBytes * 2;

    /// <summary>The characters of a hash.</summary>
    private static readonly SearchValues<char> _digits = SearchValues.Create("0123456789abcdef");

    /// <summary>How long a file is kept after its last use.</summary>
    private static readonly TimeSpan KeepTime = TimeSpan.FromDays(7);

    /// <summary>Gets a new path for a file that is being written.</summary>
    /// <returns>The path.</returns>
    internal string CreateTemporaryPath()
    {
        PrivateFile.CreateFolder(folder);
        return Path.Combine(folder, $"{Guid.NewGuid():N}.part");
    }

    /// <summary>Gets the path of a file.</summary>
    /// <param name="hash">The hash of its content.</param>
    /// <returns>The path.</returns>
    /// <exception cref="InvalidDataException">The hash is not a hash.</exception>
    internal string GetPath(string hash) => hash.Length == HashLength && !hash.AsSpan().ContainsAnyExcept(_digits)
        ? Path.Combine(folder, hash)
        : throw new InvalidDataException("The file name is not valid.");

    /// <summary>Checks whether a file is here and keeps it from being cleaned up.</summary>
    /// <param name="hash">The hash of its content.</param>
    /// <returns>Whether it is here.</returns>
    internal bool Touch(string hash)
    {
        var path = GetPath(hash);
        if (!File.Exists(path))
        {
            return false;
        }

        File.SetLastWriteTimeUtc(path, timeProvider.GetUtcNow().UtcDateTime);
        return true;
    }

    /// <summary>Stores a part of a file. The last part completes it.</summary>
    /// <param name="transfer">The transfer, which keeps two senders of the same file apart.</param>
    /// <param name="hash">The hash of the whole content.</param>
    /// <param name="offset">The position of the part.</param>
    /// <param name="total">The size of the whole content.</param>
    /// <param name="content">The part.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the part is stored.</returns>
    /// <exception cref="InvalidDataException">The file is too large or damaged.</exception>
    internal async Task PutAsync(Guid transfer, string hash, long offset, long total, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var target = GetPath(hash);
        if (total is < 0 or > MaxFile || offset < 0 || offset + content.Length > total)
        {
            throw new InvalidDataException("The file is too large.");
        }

        PrivateFile.CreateFolder(folder);
        var part = Path.Combine(folder, $"{transfer:N}.part");
        if (Touch(hash))
        {
            // The last part can come twice when the connection was lost before the answer arrived.
            File.Delete(part);
            return;
        }

        await using (var stream = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
        {
            stream.Position = offset;
            await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
        }

        if (offset + content.Length < total)
        {
            return;
        }

        var actual = await HashAsync(part, cancellationToken).ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(MemoryMarshal.AsBytes(actual.AsSpan()), MemoryMarshal.AsBytes(hash.AsSpan())))
        {
            File.Delete(part);
            throw new InvalidDataException("The file was damaged on its way.");
        }

        Keep(part, target);
    }

    /// <summary>Reads a part of a file.</summary>
    /// <param name="hash">The hash of its content.</param>
    /// <param name="offset">The position of the part.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The part, which is shorter than <see cref="HostCalls.PartSize"/> at the end of the file.</returns>
    internal async Task<byte[]> GetAsync(string hash, long offset, CancellationToken cancellationToken)
    {
        await using var stream = Open(hash);
        stream.Position = Math.Clamp(offset, 0, stream.Length);
        var part = new byte[Math.Min(HostCalls.PartSize, stream.Length - stream.Position)];
        await stream.ReadExactlyAsync(part, cancellationToken).ConfigureAwait(false);
        return part;
    }

    /// <summary>Opens a file.</summary>
    /// <param name="hash">The hash of its content.</param>
    /// <returns>The content.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal FileStream Open(string hash) => new(GetPath(hash), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

    /// <summary>Moves a temporary file into the store.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The hash of its content.</returns>
    internal async Task<string> AddAsync(string path, CancellationToken cancellationToken)
    {
        var hash = await HashAsync(path, cancellationToken).ConfigureAwait(false);
        Keep(path, GetPath(hash));
        return hash;
    }

    /// <summary>Copies a file to where an agent reads it under its own name.</summary>
    /// <param name="hash">The hash of its content.</param>
    /// <param name="target">The copy.</param>
    /// <exception cref="FileNotFoundException">The file is not here.</exception>
    internal void CopyTo(string hash, string target)
    {
        if (!Touch(hash))
        {
            throw new FileNotFoundException("An attached file did not reach this host.");
        }

        File.Copy(GetPath(hash), target, overwrite: true);
    }

    /// <summary>Deletes a file.</summary>
    /// <param name="hash">The hash of its content.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Delete(string hash) => File.Delete(GetPath(hash));

    /// <summary>Deletes files that nobody used for a week.</summary>
    internal void CleanUp()
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        var oldest = timeProvider.GetUtcNow().UtcDateTime - KeepTime;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
        {
            if (file.LastWriteTimeUtc < oldest)
            {
                file.Delete();
            }
        }
    }

    /// <summary>Gives a complete file its name. The name promises the content, so the content is on the disk first, even after a power cut.</summary>
    /// <param name="path">The file.</param>
    /// <param name="target">Its new place.</param>
    private static void Keep(string path, string target)
    {
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            stream.Flush(flushToDisk: true);
        }

        File.Move(path, target, overwrite: true);
    }

    /// <summary>Computes the hash of a file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The hash.</returns>
    private static async Task<string> HashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }
}
