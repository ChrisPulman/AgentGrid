// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Resolves the single reviewed origin without accepting implicit routing.</summary>
internal static partial class ForgeTransport
{
    /// <summary>The unsupported remote message.</summary>
    private const string InvalidRemote = "Choose a credential-free GitHub.com or GitLab.com origin URL.";

    /// <summary>The supported GitLab host.</summary>
    private const string GitLabHost = "gitlab.com";

    /// <summary>The one remote used for publication.</summary>
    private const string Origin = "origin";

    /// <summary>The separator between URI scheme and authority.</summary>
    private const string SchemeSeparator = "://";

    /// <summary>Parses a literal HTTPS or SSH repository address.</summary>
    /// <param name="url">The origin address.</param>
    /// <returns>The unsigned-in forge target.</returns>
    /// <exception cref="InvalidOperationException">The destination is unsupported or ambiguous.</exception>
    internal static ForgeTarget Parse(string url)
    {
        RequireInput(url);
        var address = NormalizeAddress(url);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || !ValidAddress(uri))
        {
            throw new InvalidOperationException(InvalidRemote);
        }

        var schemeEnd = address.IndexOf(SchemeSeparator, StringComparison.Ordinal) + SchemeSeparator.Length;
        var firstSlash = address.IndexOf('/', schemeEnd);
        var repository = firstSlash < 0 ? string.Empty : address[(firstSlash + 1)..].TrimEnd('/');
        if (repository.EndsWith(".git", StringComparison.Ordinal))
        {
            repository = repository[..^".git".Length];
        }

        RequireRepository(repository, uri.Host == GitLabHost);
        return new(uri.Host == GitLabHost, uri.Host, repository, string.Empty, url);
    }

    /// <summary>Requires matching fetch and push URLs with no custom rewrite rules.</summary>
    /// <param name="root">The local checkout.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The exact origin address.</returns>
    /// <exception cref="InvalidOperationException">Remote routing is ambiguous.</exception>
    internal static async Task<string> DestinationAsync(string root, CancellationToken token)
    {
        const string pattern = "^(url\\..*\\.(insteadof|pushinsteadof)|remote\\.origin\\.(mirror|push|receivepack)|push\\.pushoption|remote\\.pushdefault|branch\\..*\\.pushremote)$";
        var routing = await Git.RunAsync(root, ["config", "--get-regexp", pattern], token).ConfigureAwait(false);
        if (routing.Code != 1)
        {
            throw new InvalidOperationException("Remove custom Git push routing before publishing from forge review.");
        }

        var fetch = await Git.ReadAsync(root, ["remote", "get-url", "--all", Origin], token).ConfigureAwait(false);
        var push = await Git.ReadAsync(root, ["remote", "get-url", "--push", "--all", Origin], token).ConfigureAwait(false);
        if (fetch.Contains('\n', StringComparison.Ordinal) || push.Contains('\n', StringComparison.Ordinal) || fetch != push)
        {
            throw new InvalidOperationException("Origin needs one identical fetch and push destination.");
        }

        return fetch.TrimEnd('\r');
    }

    /// <summary>Converts Git's SCP spelling while preserving the literal repository path.</summary>
    /// <param name="url">The configured origin.</param>
    /// <returns>An absolute URI spelling.</returns>
    private static string NormalizeAddress(string url)
    {
        if (!url.StartsWith("git@", StringComparison.Ordinal) || url.Contains(SchemeSeparator, StringComparison.Ordinal))
        {
            return url;
        }

        var separator = url.IndexOf(':', StringComparison.Ordinal);
        return separator < 0 ? url : $"ssh://{url[..separator]}/{url[(separator + 1)..]}";
    }

    /// <summary>Checks protocol, credentials and host before using a remote URL.</summary>
    /// <param name="uri">The parsed remote.</param>
    /// <returns>Whether the URL is explicitly supported.</returns>
    private static bool ValidAddress(Uri uri)
    {
        var host = uri.Host is "github.com" or GitLabHost;
        var https = uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0;
        var ssh = uri.Scheme == "ssh" && uri.Port == -1 && uri.UserInfo == "git";
        return host && (https || ssh) && uri.Query.Length == 0 && uri.Fragment.Length == 0;
    }

    /// <summary>Rejects path aliases, options and unsupported namespaces.</summary>
    /// <param name="repository">The path with its Git suffix removed.</param>
    /// <param name="gitlab">Whether nested groups are allowed.</param>
    /// <exception cref="InvalidOperationException">The path is ambiguous.</exception>
    private static void RequireRepository(string repository, bool gitlab)
    {
        const int pair = 2;
        var segments = repository.Split('/');
        if (segments.Length < pair || (!gitlab && segments.Length != pair))
        {
            throw new InvalidOperationException(InvalidRemote);
        }

        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment[0] == '-' || segment is "." or "..")
            {
                throw new InvalidOperationException(InvalidRemote);
            }

            RequireCharacters(segment);
        }
    }

    /// <summary>Rejects ambiguous raw URLs before URI normalization.</summary>
    /// <param name="url">The configured remote.</param>
    /// <exception cref="InvalidOperationException">The address has ambiguous syntax.</exception>
    private static void RequireInput(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || url != url.Trim() || url.Contains('%', StringComparison.Ordinal) || url.Contains('\\', StringComparison.Ordinal))
        {
            throw new InvalidOperationException(InvalidRemote);
        }
    }

    /// <summary>Requires literal path component characters.</summary>
    /// <param name="segment">A namespace or repository component.</param>
    /// <exception cref="InvalidOperationException">The component contains unsupported characters.</exception>
    private static void RequireCharacters(string segment)
    {
        foreach (var character in segment)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-' or '.'))
            {
                throw new InvalidOperationException(InvalidRemote);
            }
        }
    }
}
