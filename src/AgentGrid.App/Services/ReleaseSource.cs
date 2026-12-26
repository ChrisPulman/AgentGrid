// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;

namespace AgentGrid.App.Services;

/// <summary>Finds the newest release of AgentGrid on GitHub and loads it.</summary>
/// <param name="cache">The folder for the files of the release.</param>
/// <param name="resolve">Finds where an address leads to.</param>
/// <param name="download">Loads a file.</param>
/// <param name="trust">Checks who signed the release.</param>
internal sealed class ReleaseSource(string cache, Func<Uri, CancellationToken, Task<Uri?>> resolve, Func<Uri, CancellationToken, Task<Stream>> download, UpdateTrust trust)
{
    /// <summary>The largest package to load.</summary>
    private const long MaxSize = 1024L * 1024 * 1024;

    /// <summary>Loads files. The time limit comes from the caller, because the line can be slow.</summary>
    private static readonly HttpClient _client = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Asks for addresses without following them.</summary>
    private static readonly HttpClient _asker = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>Gets the page of the newest release.</summary>
    public static Uri Latest { get; } = new("https://github.com/ChrisPulman/AgentGrid/releases/latest");

    /// <summary>Creates the source for this program.</summary>
    /// <param name="cache">The folder for the files.</param>
    /// <returns>The source.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ReleaseSource Create(string cache) => new(cache, ResolveAsync, _client.GetStreamAsync, UpdateTrust.BuiltIn);

    /// <summary>Finds the version of the newest release.</summary>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The version, or an empty string when GitHub names none.</returns>
    /// <exception cref="IOException">GitHub cannot be reached.</exception>
    internal async Task<string> FindLatestAsync(CancellationToken cancellationToken)
    {
        try
        {
            // The page of the newest release leads to the page of its tag, such as .../releases/tag/v1.2.3.
            var version = (await resolve(Latest, cancellationToken).ConfigureAwait(false))?.Segments[^1].TrimStart('v') ?? string.Empty;
            return ReleaseVersion.TryParse(version, out _) ? version : string.Empty;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new IOException("GitHub cannot be reached.", exception);
        }
    }

    /// <summary>Loads a release for this computer and checks who signed it.</summary>
    /// <param name="version">The version.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Its files.</returns>
    /// <exception cref="IOException">The release cannot be loaded.</exception>
    /// <exception cref="InvalidDataException">The release is not a signed one of AgentGrid.</exception>
    internal async Task<UpdateLibrary> LoadAsync(string version, CancellationToken cancellationToken)
    {
        var address = UpdateLibrary.GetAddress(version, RuntimeInformation.RuntimeIdentifier);
        PrivateFile.CreateFolder(cache);
        var path = Path.Combine(cache, Path.GetFileName(address.LocalPath));
        foreach (var other in Directory.GetFiles(cache))
        {
            File.Delete(other);
        }

        try
        {
            await using (var source = await download(address, cancellationToken).ConfigureAwait(false))
            await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 0, useAsync: true))
            {
                await UpdateLibrary.CopyAsync(source, target, MaxSize, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (HttpRequestException exception)
        {
            throw new IOException($"AgentGrid {version} could not be loaded from GitHub. {exception.Message}", exception);
        }

        var package = UpdatePackage.Read(await ReadListAsync(path, cancellationToken).ConfigureAwait(false), trust);
        return ProgramVersion.Shorten(package.Version) == version
            ? new(package, cache, Path.Combine(cache, "files"), OpenAsync)
            : throw new InvalidDataException($"The release {version} on GitHub contains AgentGrid {package.Version}.");

        async Task<Stream> OpenAsync(Uri wanted, CancellationToken token) =>
            wanted == address ? File.OpenRead(path) : await download(wanted, token).ConfigureAwait(false);
    }

    /// <summary>Finds where an address leads to.</summary>
    /// <param name="address">The address.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    /// <returns>The other address, or <see langword="null"/>.</returns>
    private static async Task<Uri?> ResolveAsync(Uri address, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, address);
        using var response = await _asker.SendAsync(request, cancellationToken).ConfigureAwait(false);
        return response.Headers.Location;
    }

    /// <summary>Reads the signed list out of a package.</summary>
    /// <param name="path">The package.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The list.</returns>
    /// <exception cref="InvalidDataException">The package has none.</exception>
    private static async Task<byte[]> ReadListAsync(string path, CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(path);
        if (path.EndsWith(".zip", StringComparison.Ordinal))
        {
            await using var zip = await ZipArchive.CreateAsync(file, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, cancellationToken).ConfigureAwait(false);
            foreach (var entry in zip.Entries)
            {
                if (entry.Name == UpdatePackage.FileName)
                {
                    await using var content = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                    return await ReadAsync(content, entry.Length, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        else
        {
            await using var plain = new GZipStream(file, CompressionMode.Decompress, leaveOpen: true);
            await using var tar = new TarReader(plain);
            while (await tar.GetNextEntryAsync(copyData: false, cancellationToken).ConfigureAwait(false) is { } entry)
            {
                if (entry.DataStream is { } content && Path.GetFileName(entry.Name) == UpdatePackage.FileName)
                {
                    return await ReadAsync(content, entry.Length, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        throw new InvalidDataException("The release has no signed list of its files.");
    }

    /// <summary>Reads the list.</summary>
    /// <param name="content">Where to read it.</param>
    /// <param name="size">Its size.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The list.</returns>
    /// <exception cref="InvalidDataException">The list is too large.</exception>
    private static async Task<byte[]> ReadAsync(Stream content, long size, CancellationToken cancellationToken)
    {
        if (size > UpdatePackage.MaxSize)
        {
            throw new InvalidDataException("The signed list of the release is too large.");
        }

        var list = new byte[size];
        await content.ReadExactlyAsync(list, cancellationToken).ConfigureAwait(false);
        return list;
    }
}
