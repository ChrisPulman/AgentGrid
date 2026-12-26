// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;

namespace AgentGrid.App.Services;

/// <summary>Has the files of this program's version for every platform. Nothing leaves it that is not on the signed list.</summary>
/// <param name="package">The signed list.</param>
/// <param name="programs">The folder with the programs of this computer.</param>
/// <param name="cache">The folder for the files of other platforms.</param>
/// <param name="download">Loads an archive of the release.</param>
internal sealed class UpdateLibrary(UpdatePackage package, string programs, string cache, Func<Uri, CancellationToken, Task<Stream>> download)
{
    /// <summary>The space to work with.</summary>
    private const int BufferSize = 128 * 1024;

    /// <summary>How much larger an archive may be than its files. Good compression makes it smaller.</summary>
    private const long Tolerance = 16L * 1024 * 1024;

    /// <summary>The end of the name of a file that is not complete.</summary>
    private const string PartName = ".part";

    /// <summary>Loads archives. The time limit comes from the caller, because the line can be slow.</summary>
    private static readonly HttpClient _client = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Gets the signed list.</summary>
    public UpdatePackage Package => package;

    /// <summary>Gets the version as people read it.</summary>
    public string Version { get; } = ProgramVersion.Shorten(package.Version);

    /// <summary>Loads the list next to the programs.</summary>
    /// <param name="programs">The folder with the programs of this computer.</param>
    /// <param name="cache">The folder for the files of other platforms.</param>
    /// <returns>The files, or <see langword="null"/> when this program does not come from a release.</returns>
    internal static UpdateLibrary? Load(string programs, string cache)
    {
        try
        {
            // After an update the list can belong to a version that has not started yet.
            var package = UpdatePackage.Find(programs, UpdateTrust.BuiltIn);
            if (package is null || ProgramVersion.Shorten(package.Version) != ProgramVersion.Shorten(ProgramVersion.Current))
            {
                return null;
            }

            CleanUp(package, cache);
            return new(package, programs, cache, _client.GetStreamAsync);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceError(exception.Message);
            return null;
        }
    }

    /// <summary>Finds the package of a release.</summary>
    /// <param name="version">The version.</param>
    /// <param name="platform">The platform.</param>
    /// <returns>Its address.</returns>
    internal static Uri GetAddress(string version, string platform) =>
        new($"https://github.com/ChrisPulman/AgentGrid/releases/download/v{version}/agentgrid-{version}-{platform}{(IsZip(platform) ? ".zip" : ".tar.gz")}");

    /// <summary>Copies content that has a known limit.</summary>
    /// <param name="source">The content.</param>
    /// <param name="target">Receives it.</param>
    /// <param name="limit">The most bytes to accept.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when everything is copied.</returns>
    /// <exception cref="IOException">There is more than expected.</exception>
    internal static async Task CopyAsync(Stream source, FileStream target, long limit, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            var size = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            while (size > 0)
            {
                limit -= size;
                if (limit < 0)
                {
                    throw new IOException("The release on GitHub is larger than it may be.");
                }

                await target.WriteAsync(buffer.AsMemory(0, size), cancellationToken).ConfigureAwait(false);
                size = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Opens a file of the version.</summary>
    /// <param name="file">The file.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Its content.</returns>
    /// <exception cref="IOException">The file cannot be loaded.</exception>
    internal async Task<Stream> OpenAsync(UpdateFile file, CancellationToken cancellationToken)
    {
        var isOwn = file.Platform == RuntimeInformation.RuntimeIdentifier;
        var kept = Path.Combine(cache, file.Hash);
        var content = isOwn ? await TryOpenAsync(Path.Combine(programs, file.Name), file, cancellationToken).ConfigureAwait(false) : null;
        content ??= await TryOpenAsync(kept, file, cancellationToken).ConfigureAwait(false);
        if (content is not null)
        {
            return content;
        }

        await FetchAsync(file.Platform, cancellationToken).ConfigureAwait(false);
        return await TryOpenAsync(kept, file, cancellationToken).ConfigureAwait(false)
            ?? throw new IOException($"The release {Version} on GitHub has another {file.Name} for {file.Platform} than its signed list.");
    }

    /// <summary>Checks which kind of package a platform has.</summary>
    /// <param name="platform">The platform.</param>
    /// <returns>Whether it is a zip file.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsZip(string platform) => platform.StartsWith("win-", StringComparison.Ordinal);

    /// <summary>Deletes the files of other versions.</summary>
    /// <param name="package">The list of this version.</param>
    /// <param name="cache">The folder.</param>
    private static void CleanUp(UpdatePackage package, string cache)
    {
        if (!Directory.Exists(cache))
        {
            return;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in package.List.Files)
        {
            _ = names.Add(file.Hash);
        }

        foreach (var path in Directory.GetFiles(cache))
        {
            if (!names.Contains(Path.GetFileName(path)))
            {
                File.Delete(path);
            }
        }
    }

    /// <summary>Opens a file when it is the right one.</summary>
    /// <param name="path">Where it may be.</param>
    /// <param name="file">What it has to be.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Its content, or <see langword="null"/>.</returns>
    private static async Task<FileStream?> TryOpenAsync(string path, UpdateFile file, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        // The same open file is checked and sent, so nobody can put another one in between.
        var content = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, BufferSize, useAsync: true);
        try
        {
            var isRight = content.Length == file.Size && Secrets.AreEqual(await HashAsync(content, cancellationToken).ConfigureAwait(false), file.Hash);
            content.Position = 0;
            if (isRight)
            {
                return content;
            }
        }
        catch
        {
            await content.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        await content.DisposeAsync().ConfigureAwait(false);
        return null;
    }

    /// <summary>Computes the hash of a file.</summary>
    /// <param name="content">The file.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The hash.</returns>
    private static async Task<string> HashAsync(FileStream content, CancellationToken cancellationToken) =>
        Convert.ToHexStringLower(await SHA256.HashDataAsync(content, cancellationToken).ConfigureAwait(false));

    /// <summary>Loads the archive for a platform from the release and keeps its files.</summary>
    /// <param name="platform">The platform.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when the files are there.</returns>
    /// <exception cref="IOException">The archive cannot be loaded.</exception>
    private async Task FetchAsync(string platform, CancellationToken cancellationToken)
    {
        var isZip = IsZip(platform);
        var address = GetAddress(Version, platform);
        var files = package.FindFiles(platform, hasApp: true);
        var limit = Tolerance;
        foreach (var file in files)
        {
            limit += file.Size;
        }

        try
        {
            PrivateFile.CreateFolder(cache);
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                BufferSize = BufferSize,
                Options = FileOptions.DeleteOnClose | FileOptions.Asynchronous,
            };
            await using var archive = new FileStream(Path.Combine(cache, $"{Guid.NewGuid():N}{PartName}"), options);
            await using (var source = await download(address, cancellationToken).ConfigureAwait(false))
            {
                await CopyAsync(source, archive, limit, cancellationToken).ConfigureAwait(false);
            }

            archive.Position = 0;
            await (isZip ? ReadZipAsync(archive, files, cancellationToken) : ReadTarAsync(archive, files, cancellationToken)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidDataException)
        {
            throw new IOException($"The files for {platform} could not be loaded from the release {Version} on GitHub. {exception.Message}", exception);
        }
    }

    /// <summary>Keeps the files of a zip file.</summary>
    /// <param name="archive">The archive.</param>
    /// <param name="files">The files to keep.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when they are kept.</returns>
    private async Task ReadZipAsync(FileStream archive, UpdateFile[] files, CancellationToken cancellationToken)
    {
        await using var zip = await ZipArchive.CreateAsync(archive, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, cancellationToken).ConfigureAwait(false);
        foreach (var entry in zip.Entries)
        {
            if (Array.Find(files, file => file.Name == entry.Name) is not { } file)
            {
                continue;
            }

            await using var content = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
            await KeepAsync(content, file, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Keeps the files of a compressed tar file.</summary>
    /// <param name="archive">The archive.</param>
    /// <param name="files">The files to keep.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when they are kept.</returns>
    private async Task ReadTarAsync(FileStream archive, UpdateFile[] files, CancellationToken cancellationToken)
    {
        await using var plain = new GZipStream(archive, CompressionMode.Decompress, leaveOpen: true);
        await using var tar = new TarReader(plain);
        while (await tar.GetNextEntryAsync(copyData: false, cancellationToken).ConfigureAwait(false) is { } entry)
        {
            var name = Path.GetFileName(entry.Name);
            if (entry.DataStream is { } content && Array.Find(files, file => file.Name == name) is { } file)
            {
                await KeepAsync(content, file, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Keeps a file when it is the right one. Its name is its hash, so a wrong one is never used.</summary>
    /// <param name="content">The content.</param>
    /// <param name="file">What it has to be.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when the file is kept.</returns>
    private async Task KeepAsync(Stream content, UpdateFile file, CancellationToken cancellationToken)
    {
        var path = Path.Combine(cache, file.Hash);
        var part = $"{path}.{Guid.NewGuid():N}{PartName}";
        try
        {
            await using (var target = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                await CopyAsync(content, target, file.Size, cancellationToken).ConfigureAwait(false);
            }

            File.Move(part, path, overwrite: true);
        }
        finally
        {
            File.Delete(part);
        }
    }
}
