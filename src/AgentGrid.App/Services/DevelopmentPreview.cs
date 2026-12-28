// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.Services;

/// <summary>Runs an explicitly trusted local frontend in disposable, isolated state.</summary>
internal static class DevelopmentPreview
{
    /// <summary>The largest archive and individual expanded file.</summary>
    private const long MaxFile = 512L * 1024 * 1024;

    /// <summary>The largest expanded package.</summary>
    private const long MaxExpanded = 1024L * 1024 * 1024;

    /// <summary>The transfer buffer size.</summary>
    private const int BufferSize = 64 * 1024;

    /// <summary>The maximum number of archive entries.</summary>
    private const int MaxEntries = 4096;

    /// <summary>The largest compatibility declaration.</summary>
    private const int MaxMarker = 256;

    /// <summary>The largest relative entry name.</summary>
    private const int MaxPath = 1024;

    /// <summary>The largest filename segment.</summary>
    private const int MaxSegment = 100;

    /// <summary>The hexadecimal SHA-256 length.</summary>
    private const int HashLength = 64;

    /// <summary>The Unix entry type shift.</summary>
    private const int UnixShift = 16;

    /// <summary>The Unix entry type mask.</summary>
    private const int UnixMask = 0xF000;

    /// <summary>The Unix directory entry type.</summary>
    private const int UnixDirectory = 0x4000;

    /// <summary>The Unix ordinary file entry type.</summary>
    private const int UnixFile = 0x8000;

    /// <summary>The result for an invalid pin.</summary>
    private const int InvalidPin = 2;

    /// <summary>The result for an invalid package.</summary>
    private const int InvalidPackage = 3;

    /// <summary>The result for an operating-system failure.</summary>
    private const int OperatingFailure = 4;

    /// <summary>The compatibility declaration at the archive root.</summary>
    private const string Marker = "agentgrid-preview.txt";

    /// <summary>Windows aliases forbidden on every platform.</summary>
    private static readonly HashSet<string> _devices =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    /// <summary>Checks a caller-pinned archive and waits for its isolated frontend to exit.</summary>
    /// <param name="archivePath">A local ZIP selected explicitly by the user.</param>
    /// <param name="trustedSha256">An independently supplied SHA-256 digest.</param>
    /// <param name="launch">An optional process launcher for tests.</param>
    /// <returns>The child exit code, 2 for an invalid pin, 3 for an invalid package, or 4 for an operating-system failure.</returns>
    internal static async Task<int> RunAsync(string archivePath, string trustedSha256, Func<ProcessStartInfo, Task<int>>? launch = null)
    {
        if (!ValidPin(trustedSha256))
        {
            return InvalidPin;
        }

        var staging = Path.Combine(Path.GetTempPath(), $"agentgrid-preview-{Guid.NewGuid():N}");
        var result = OperatingFailure;
        try
        {
            PrivateFile.CreateFolder(staging);
            result = await PrepareAsync(archivePath, trustedSha256, staging, launch ?? LaunchAsync).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsInvalid(exception))
        {
            Trace.TraceError(exception.Message);
            result = InvalidPackage;
        }
        catch (Exception exception) when (IsOperatingFailure(exception))
        {
            Trace.TraceError(exception.Message);
        }
        finally
        {
            result = CleanUp(staging, result);
        }

        return result;
    }

    /// <summary>Checks the complete hexadecimal pin.</summary>
    /// <param name="pin">The supplied digest.</param>
    /// <returns>Whether every character is a hexadecimal digit.</returns>
    private static bool ValidPin(string? pin)
    {
        if (pin is null || pin.Length != HashLength)
        {
            return false;
        }

        foreach (var character in pin)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Classifies package validation errors.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns>Whether it describes invalid input.</returns>
    private static bool IsInvalid(Exception exception) => exception is InvalidDataException or DecoderFallbackException or ArgumentException;

    /// <summary>Classifies operating-system errors.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns>Whether it is an expected operating-system failure.</returns>
    private static bool IsOperatingFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException;

    /// <summary>Snapshots, verifies, extracts and launches one isolated frontend.</summary>
    /// <param name="archivePath">The selected archive.</param>
    /// <param name="pin">The trusted digest.</param>
    /// <param name="staging">The private staging directory.</param>
    /// <param name="launch">The process launcher.</param>
    /// <returns>The frontend's exit code.</returns>
    /// <exception cref="InvalidDataException">The digest does not match.</exception>
    private static async Task<int> PrepareAsync(string archivePath, string pin, string staging, Func<ProcessStartInfo, Task<int>> launch)
    {
        await using var snapshot = new FileStream(Path.Combine(staging, "archive.zip"), FileOptionsForSnapshot());
        await using (var source = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true))
        {
            await CopyBoundedAsync(source, snapshot, MaxFile).ConfigureAwait(false);
        }

        snapshot.Position = 0;
        var digest = await SHA256.HashDataAsync(snapshot).ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(digest, Convert.FromHexString(pin)))
        {
            throw new InvalidDataException("The preview archive does not match the trusted digest.");
        }

        snapshot.Position = 0;
        var contents = Path.Combine(staging, "app");
        var home = Path.Combine(staging, "home");
        PrivateFile.CreateFolder(contents);
        PrivateFile.CreateFolder(home);
        await ExtractAsync(snapshot, contents).ConfigureAwait(false);
        var executable = await CheckFrontendAsync(contents).ConfigureAwait(false);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, WorkingDirectory = contents };
        start.ArgumentList.Add("--isolated-frontend");
        start.Environment[AgentGridPaths.HomeVariable] = home;
        return await launch(start).ConfigureAwait(false);
    }

    /// <summary>Creates private, exclusive snapshot file options.</summary>
    /// <returns>The snapshot options.</returns>
    private static FileStreamOptions FileOptionsForSnapshot()
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            BufferSize = BufferSize,
            Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose,
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }

    /// <summary>Checks compatibility and grants execution only to the frontend.</summary>
    /// <param name="contents">The extracted root.</param>
    /// <returns>The absolute frontend path.</returns>
    /// <exception cref="InvalidDataException">The marker or frontend is absent or incompatible.</exception>
    private static async Task<string> CheckFrontendAsync(string contents)
    {
        var marker = Path.Combine(contents, Marker);
        if (!File.Exists(marker) || new FileInfo(marker).Length > MaxMarker)
        {
            throw new InvalidDataException("The preview compatibility declaration is missing or too large.");
        }

        var declaration = await File.ReadAllTextAsync(marker, new UTF8Encoding(false, true)).ConfigureAwait(false);
        if (declaration.Trim() != $"{RuntimeInformation.RuntimeIdentifier}/{ProtocolLimits.Version}")
        {
            throw new InvalidDataException("The preview platform or protocol is incompatible.");
        }

        var executable = Path.Combine(contents, OperatingSystem.IsWindows() ? "AgentGrid.exe" : "AgentGrid");
        if (!File.Exists(executable))
        {
            throw new InvalidDataException("The preview frontend is missing.");
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return executable;
    }

    /// <summary>Extracts ordinary bounded entries with unambiguous relative names.</summary>
    /// <param name="source">The verified private snapshot.</param>
    /// <param name="contents">The extraction root.</param>
    /// <returns>A task that ends when extraction completes.</returns>
    /// <exception cref="InvalidDataException">Archive counts, names or expanded sizes exceed their limits.</exception>
    private static async Task ExtractAsync(Stream source, string contents)
    {
        await using var archive = await ZipArchive.CreateAsync(source, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, CancellationToken.None).ConfigureAwait(false);
        if (archive.Entries.Count is 0 or > MaxEntries)
        {
            throw new InvalidDataException("The preview archive has too many entries.");
        }

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var entry in archive.Entries)
        {
            var directory = entry.FullName.EndsWith('/');
            var name = directory ? entry.FullName[..^1] : entry.FullName;
            ValidateEntry(entry, directory, total);
            if (!known.Add(name) || !SafeName(name))
            {
                throw new InvalidDataException("The preview archive contains an unsafe entry name.");
            }

            total += entry.Length;
            var root = Path.GetFullPath(contents) + Path.DirectorySeparatorChar;
            var target = Path.GetFullPath(Path.Combine(contents, name));
            if (!target.StartsWith(root, StringComparison.Ordinal))
            {
                throw new InvalidDataException("The preview archive escapes its extraction root.");
            }

            await ExtractEntryAsync(entry, target, directory).ConfigureAwait(false);
        }
    }

    /// <summary>Rejects special entries and excessive declared sizes.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="directory">Whether the name describes a directory.</param>
    /// <param name="total">The previously declared expanded size.</param>
    /// <exception cref="InvalidDataException">The entry has invalid attributes or size.</exception>
    private static void ValidateEntry(ZipArchiveEntry entry, bool directory, long total)
    {
        var kind = (entry.ExternalAttributes >> UnixShift) & UnixMask;
        if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 || (kind != 0 && kind != (directory ? UnixDirectory : UnixFile)))
        {
            throw new InvalidDataException("The preview archive contains a special entry.");
        }

        if (entry.Length < 0 || entry.Length > MaxFile || total > MaxExpanded - entry.Length || (directory && entry.Length != 0))
        {
            throw new InvalidDataException("The preview archive exceeds its expanded size limits.");
        }
    }

    /// <summary>Writes one already validated entry.</summary>
    /// <param name="entry">The bounded ordinary entry.</param>
    /// <param name="target">The sanitized destination.</param>
    /// <param name="directory">Whether to create a directory.</param>
    /// <returns>A task that ends after writing.</returns>
    /// <exception cref="InvalidDataException">The expanded content does not match its declared length.</exception>
    private static async Task ExtractEntryAsync(ZipArchiveEntry entry, string target, bool directory)
    {
        if (directory)
        {
            PrivateFile.CreateFolder(target);
            return;
        }

        PrivateFile.CreateFolder(Path.GetDirectoryName(target)!);
        var options = FileOptionsForSnapshot();
        options.Access = FileAccess.Write;
        options.Options = FileOptions.Asynchronous;
        await using var output = new FileStream(target, options);
        await using var input = await entry.OpenAsync().ConfigureAwait(false);
        await CopyBoundedAsync(input, output, entry.Length).ConfigureAwait(false);
        if (output.Length != entry.Length)
        {
            throw new InvalidDataException("The preview entry is incomplete.");
        }
    }

    /// <summary>Copies bytes while enforcing the declared bound on actual content.</summary>
    /// <param name="source">The readable source.</param>
    /// <param name="target">The writable destination.</param>
    /// <param name="limit">The largest accepted byte count.</param>
    /// <returns>A task that ends when the source is exhausted.</returns>
    /// <exception cref="InvalidDataException">More content arrived than allowed.</exception>
    private static async Task CopyBoundedAsync(Stream source, Stream target, long limit)
    {
        var buffer = new byte[BufferSize];
        int count;
        while ((count = await source.ReadAsync(buffer).ConfigureAwait(false)) != 0)
        {
            limit -= count;
            if (limit < 0)
            {
                throw new InvalidDataException("The preview content exceeds its size limit.");
            }

            await target.WriteAsync(buffer.AsMemory(0, count)).ConfigureAwait(false);
        }
    }

    /// <summary>Checks every component of an archive name.</summary>
    /// <param name="name">The relative name.</param>
    /// <returns>Whether the name has only safe components.</returns>
    private static bool SafeName(string name)
    {
        if (name.Length > MaxPath)
        {
            return false;
        }

        foreach (var segment in name.Split('/'))
        {
            if (!SafeSegment(segment))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Rejects traversal, devices, alternate streams and filename aliases.</summary>
    /// <param name="segment">One path component.</param>
    /// <returns>Whether it is an ordinary unambiguous filename.</returns>
    private static bool SafeSegment(string segment)
    {
        if (segment.Length is 0 or > MaxSegment || segment.EndsWith('.'))
        {
            return false;
        }

        foreach (var character in segment)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('.' or '_' or '-'))
            {
                return false;
            }
        }

        return !_devices.Contains(segment.Split('.')[0]);
    }

    /// <summary>Waits for the explicitly selected frontend process.</summary>
    /// <param name="start">The isolated launch configuration.</param>
    /// <returns>The child's exit code.</returns>
    /// <exception cref="IOException">The process could not start.</exception>
    private static async Task<int> LaunchAsync(ProcessStartInfo start)
    {
        using var child = Process.Start(start) ?? throw new IOException("The preview frontend could not start.");
        var status = await child.WaitForExitStatusAsync(CancellationToken.None).ConfigureAwait(false);
        return status.ExitCode;
    }

    /// <summary>Cleans up owned staging paths and records any cleanup failure.</summary>
    /// <param name="staging">The owned root.</param>
    /// <param name="result">The previous result.</param>
    /// <returns>The original result, or the operating-system failure code.</returns>
    private static int CleanUp(string staging, int result)
    {
        try
        {
            if (Directory.Exists(staging))
            {
                DeleteOwned(staging);
            }

            return result;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceError(exception.Message);
            return OperatingFailure;
        }
    }

    /// <summary>Deletes owned paths, unlinking child-created links without following them.</summary>
    /// <param name="path">The owned path to remove.</param>
    private static void DeleteOwned(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.Directory) == 0)
        {
            File.Delete(path);
        }
        else if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            Directory.Delete(path);
        }
        else
        {
            foreach (var child in Directory.EnumerateFileSystemEntries(path))
            {
                DeleteOwned(child);
            }

            Directory.Delete(path);
        }
    }
}
