// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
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

    /// <summary>The largest public release listing to read.</summary>
    private const int MaxListingSize = 1024 * 1024;

    /// <summary>The largest supported bare version.</summary>
    private const int MaxVersionLength = 128;

    /// <summary>The deepest supported release listing.</summary>
    private const int MaxListingDepth = 16;

    /// <summary>The limit for a public listing request.</summary>
    private static readonly TimeSpan _listingTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Loads files. The time limit comes from the caller, because the line can be slow.</summary>
    private static readonly HttpClient _client = CreateClient();

    /// <summary>Asks for addresses without following them.</summary>
    private static readonly HttpClient _asker = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>Gets the page of the newest release.</summary>
    public static Uri Latest { get; } = new("https://github.com/ChrisPulman/AgentGrid/releases/latest");

    /// <summary>Gets a bounded page of recent public releases, including previews.</summary>
    internal static Uri Releases { get; } = new("https://api.github.com/repos/ChrisPulman/AgentGrid/releases?per_page=100");

    /// <summary>Creates the source for this program.</summary>
    /// <param name="cache">The folder for the files.</param>
    /// <returns>The source.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ReleaseSource Create(string cache) => new(cache, ResolveAsync, _client.GetStreamAsync, UpdateTrust.BuiltIn);

    /// <summary>Checks a bare version for channel membership and safe use in release paths.</summary>
    /// <param name="version">The version without a tag prefix.</param>
    /// <param name="preview">Whether prereleases are allowed.</param>
    /// <returns>Whether the version is allowed.</returns>
    internal static bool IsAllowed(string version, bool preview)
    {
        if (version.Length is 0 or > MaxVersionLength || !ReleaseVersion.TryParse(version, out var parsed))
        {
            return false;
        }

        if (!preview && parsed.Label.Length != 0)
        {
            return false;
        }

        var parts = version.Split('+');
        if (!ValidBuild(parts) || !ValidCharacters(version))
        {
            return false;
        }

        var dash = parts[0].IndexOf('-');
        return dash < 0 || (preview && ValidIdentifiers(parts[0][(dash + 1)..]));
    }

    /// <summary>Finds the version of the newest release.</summary>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The version, or an empty string when GitHub names none.</returns>
    /// <exception cref="IOException">GitHub cannot be reached.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task<string> FindLatestAsync(CancellationToken cancellationToken) => FindLatestAsync(false, cancellationToken);

    /// <summary>Finds the newest release allowed by the selected channel.</summary>
    /// <param name="preview">Whether to include prereleases.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The version, or an empty string when no release qualifies.</returns>
    /// <exception cref="IOException">GitHub cannot be reached.</exception>
    /// <exception cref="InvalidDataException">The public release listing is invalid.</exception>
    internal async Task<string> FindLatestAsync(bool preview, CancellationToken cancellationToken)
    {
        try
        {
            if (preview)
            {
                return await FindPreviewAsync(cancellationToken).ConfigureAwait(false);
            }

            // The page of the newest release leads to the page of its tag, such as .../releases/tag/v1.2.3.
            var tag = (await resolve(Latest, cancellationToken).ConfigureAwait(false))?.Segments[^1] ?? string.Empty;
            var version = tag.StartsWith('v') ? tag[1..] : tag;
            return IsAllowed(version, false) ? version : string.Empty;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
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
        if (!IsAllowed(version, true))
        {
            throw new InvalidDataException("The release version is invalid.");
        }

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

    /// <summary>Checks nonempty dot-separated release identifiers.</summary>
    /// <param name="text">The identifiers.</param>
    /// <returns>Whether every identifier is nonempty.</returns>
    private static bool ValidIdentifiers(string text)
    {
        foreach (var part in text.AsSpan().Split('.'))
        {
            if (text.AsSpan()[part].IsEmpty)
            {
                return false;
            }
        }

        return text.Length != 0;
    }

    /// <summary>Checks the optional build identifiers.</summary>
    /// <param name="parts">The version and optional build.</param>
    /// <returns>Whether the build is valid.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ValidBuild(string[] parts) => parts.Length <= 2 && (parts.Length != 2 || ValidIdentifiers(parts[1]));

    /// <summary>Checks every character for safe use in a release path.</summary>
    /// <param name="version">The version.</param>
    /// <returns>Whether every character is safe.</returns>
    private static bool ValidCharacters(string version)
    {
        foreach (var character in version)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('.' or '-' or '+'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Copies the bounded public listing.</summary>
    /// <param name="source">The download stream.</param>
    /// <param name="content">The bounded buffer.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The copy.</returns>
    /// <exception cref="InvalidDataException">The listing is too large.</exception>
    private static async Task ReadListingAsync(Stream source, MemoryStream content, CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        int count;
        while ((count = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) != 0)
        {
            if (content.Length + count > MaxListingSize)
            {
                throw new InvalidDataException("GitHub returned an oversized release listing.");
            }

            await content.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Finds the newest eligible version in the public listing.</summary>
    /// <param name="content">The JSON buffer.</param>
    /// <returns>The newest version.</returns>
    /// <exception cref="InvalidDataException">The listing is invalid.</exception>
    private static string ParseListing(MemoryStream content)
    {
        try
        {
            using var document = JsonDocument.Parse(content.GetBuffer().AsMemory(0, checked((int)content.Length)), new JsonDocumentOptions { MaxDepth = MaxListingDepth });
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("GitHub returned an invalid release listing.");
            }

            var latest = string.Empty;
            foreach (var release in document.RootElement.EnumerateArray())
            {
                var version = ReadVersion(release);
                if (IsAllowed(version, true) && (latest.Length == 0 || ReleaseVersion.IsNewer(version, latest)))
                {
                    latest = version;
                }
            }

            return latest;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("GitHub returned an invalid release listing.", exception);
        }
    }

    /// <summary>Reads a version only from an explicitly public release.</summary>
    /// <param name="release">The release object.</param>
    /// <returns>The version or an empty string.</returns>
    private static string ReadVersion(JsonElement release)
    {
        if (release.ValueKind != JsonValueKind.Object
            || !release.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False
            || !release.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        var text = tag.GetString() ?? string.Empty;
        return text.StartsWith('v') ? text[1..] : text;
    }

    /// <summary>Creates a streaming client with GitHub's required client identity.</summary>
    /// <returns>The download client.</returns>
    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AgentGrid/1.0");
        return client;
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

    /// <summary>Reads recent releases without trusting their contents as an installable package.</summary>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The newest allowed version.</returns>
    /// <exception cref="InvalidDataException">The release listing is invalid.</exception>
    private async Task<string> FindPreviewAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_listingTimeout);
        await using var source = await download(Releases, timeout.Token).ConfigureAwait(false);
        await using var content = new MemoryStream();
        await ReadListingAsync(source, content, timeout.Token).ConfigureAwait(false);
        return ParseListing(content);
    }
}
