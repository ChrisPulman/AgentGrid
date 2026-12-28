// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Http.Headers;
using System.Text;

namespace AgentGrid.Engine.Managed;

/// <summary>Reads bounded, explicitly provisioned managed configuration layers.</summary>
/// <param name="node">The node data directory.</param>
/// <param name="http">An optional transport used by tests.</param>
internal sealed partial class ManagedSources(string node, HttpClient? http = null)
{
    /// <summary>The maximum encoded document size.</summary>
    private const int MaximumBytes = 65_536;

    /// <summary>The remote operation deadline in seconds.</summary>
    private const int TimeoutSeconds = 10;

    /// <summary>The remote source label.</summary>
    private const string RemoteSource = "Remote";

    /// <summary>The project source label.</summary>
    private const string ProjectSource = "Project";

    /// <summary>The strict document decoder.</summary>
    private static readonly UTF8Encoding _decoder = new(false, true);

    /// <summary>The shared credential-free, redirect-free transport.</summary>
    private static readonly HttpClient _transport = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, Credentials = null, UseProxy = false });

    /// <summary>Reads available layers in precedence order.</summary>
    /// <param name="project">The project identifier.</param>
    /// <param name="folder">The project working directory.</param>
    /// <param name="token">The caller cancellation token.</param>
    /// <returns>The available layers.</returns>
    internal async Task<ManagedLayer[]> ReadAsync(Guid project, string folder, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var layers = new List<ManagedLayer>();
        var managed = Path.Combine(node, "managed");
        await AddFileAsync(layers, "Machine", Path.Combine(managed, "machine.json"), token);
        await AddRemoteAsync(layers, Path.Combine(managed, "remote.url"), token);
        await AddFileAsync(layers, "User", Path.Combine(managed, "user.json"), token);
        if (project != Guid.Empty)
        {
            var path = ProjectPath(folder);
            if (path is not null)
            {
                await AddFileAsync(layers, ProjectSource, path, token);
            }

            await AddFileAsync(layers, "Local", Path.Combine(managed, "local", $"{project:N}.json"), token);
        }

        token.ThrowIfCancellationRequested();
        return [.. layers];
    }

    /// <summary>Adds an optional local layer.</summary>
    /// <param name="layers">The collected layers.</param>
    /// <param name="source">The source label.</param>
    /// <param name="path">The document path.</param>
    /// <param name="token">The caller token.</param>
    /// <returns>The pending operation.</returns>
    private static async Task AddFileAsync(List<ManagedLayer> layers, string source, string path, CancellationToken token)
    {
        var json = await ReadFileAsync(source, path, token);
        if (json is not null)
        {
            layers.Add(new(source, json));
        }
    }

    /// <summary>Reads an optional local document without exposing filesystem details.</summary>
    /// <param name="source">The source label.</param>
    /// <param name="path">The document path.</param>
    /// <param name="token">The caller token.</param>
    /// <returns>The document or null when absent.</returns>
    private static async Task<string?> ReadFileAsync(string source, string path, CancellationToken token)
    {
        try
        {
            var directory = Path.GetDirectoryName(path)!;
            var boundary = source == "Local" ? Path.GetDirectoryName(directory)! : directory;
            CheckLinks(path, boundary);
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, MaximumBytes, FileOptions.Asynchronous);
            return await ReadBoundedAsync(stream, token);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception error) when (IsReadFailure(error))
        {
            throw Failure(source);
        }
    }

    /// <summary>Decodes a bounded UTF-8 stream.</summary>
    /// <param name="stream">The input stream.</param>
    /// <param name="token">The caller token.</param>
    /// <returns>The strict UTF-8 text.</returns>
    /// <exception cref="InvalidDataException">The document exceeds the permitted size.</exception>
    private static async Task<string> ReadBoundedAsync(Stream stream, CancellationToken token)
    {
        var bytes = new byte[MaximumBytes + 1];
        var count = 0;
        while (count < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(count), token);
            if (read == 0)
            {
                return _decoder.GetString(bytes, 0, count).TrimStart('\uFEFF');
            }

            count += read;
        }

        throw new InvalidDataException();
    }

    /// <summary>Rejects reparse points within the designated configuration scope.</summary>
    /// <param name="path">The document path.</param>
    /// <param name="boundary">The inclusive directory boundary.</param>
    /// <exception cref="InvalidDataException">The scope contains an unsafe filesystem entry.</exception>
    private static void CheckLinks(string path, string boundary)
    {
        var fullBoundary = Path.GetFullPath(boundary);
        var fullPath = Path.GetFullPath(path);
        for (var current = fullPath; current is not null; current = Path.GetDirectoryName(current))
        {
            var attributes = Attributes(current);
            if (attributes is { } value && (value & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException();
            }

            if (current != fullPath && attributes is { } parent && (parent & FileAttributes.Directory) == 0)
            {
                throw new InvalidDataException();
            }

            if (string.Equals(current, fullBoundary, StringComparison.Ordinal))
            {
                break;
            }
        }
    }

    /// <summary>Reads entry attributes without hiding access failures.</summary>
    /// <param name="path">The entry path.</param>
    /// <returns>The attributes or null for an absent entry.</returns>
    private static FileAttributes? Attributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Recognizes failures that must be reported without private details.</summary>
    /// <param name="error">The captured error.</param>
    /// <returns>Whether the error is a source failure.</returns>
    private static bool IsReadFailure(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    /// <summary>Creates a safe source-specific failure.</summary>
    /// <param name="source">The source label.</param>
    /// <returns>The safe error.</returns>
    private static InvalidOperationException Failure(string source) => new($"{source} managed configuration is unavailable or invalid.");

    /// <summary>Validates the restricted remote address.</summary>
    /// <param name="address">The provisioned address.</param>
    /// <returns>The validated URI.</returns>
    private static Uri RemoteUri(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw Failure(RemoteSource);
        }

        if (uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw Failure(RemoteSource);
        }

        return uri;
    }

    /// <summary>Loads the optional remote source from its owner-provisioned endpoint.</summary>
    /// <param name="layers">The collected layers.</param>
    /// <param name="path">The endpoint file.</param>
    /// <param name="token">The caller token.</param>
    /// <returns>The pending operation.</returns>
    private async Task AddRemoteAsync(List<ManagedLayer> layers, string path, CancellationToken token)
    {
        var address = await ReadFileAsync(RemoteSource, path, token);
        if (address is null)
        {
            return;
        }

        var uri = RemoteUri(address.Trim());
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
            using var response = await (http ?? _transport).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            if (!response.IsSuccessStatusCode || (response.RequestMessage?.RequestUri is { } actual && actual != uri))
            {
                throw Failure(RemoteSource);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            layers.Add(new(RemoteSource, await ReadBoundedAsync(stream, deadline.Token), true));
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw Failure(RemoteSource);
        }
        catch (Exception error) when (IsReadFailure(error) || error is HttpRequestException)
        {
            throw Failure(RemoteSource);
        }
    }
}
