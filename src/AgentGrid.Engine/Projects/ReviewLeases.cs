// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Engine.Projects;

/// <summary>Restricts rewritten-history pushes to a reviewed origin branch and explicit expected commit.</summary>
internal static class ReviewLeases
{
    /// <summary>The revision inspection command.</summary>
    private const string Revision = "rev-parse";

    /// <summary>The configuration command.</summary>
    private const string Config = "config";

    /// <summary>The only supported remote.</summary>
    private const string Origin = "origin";

    /// <summary>Reviews are process-local, identity-bound, and single use.</summary>
    private static readonly ConditionalWeakTable<ReviewLease, Identity> _reviews = new();

    /// <summary>Inspects the live destination without fetching or changing tracking refs.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>A one-use review.</returns>
    internal static async Task<ReviewLease> PreviewAsync(string root, CancellationToken token)
    {
        var identity = await InspectAsync(root, token).ConfigureAwait(false);
        var counts = await ReadAsync(root, ["rev-list", "--left-right", "--count", $"{identity.Remote}...{identity.Local}"], token).ConfigureAwait(false);
        var totals = counts.Split('\t');
        var removed = await ReadAsync(root, ["log", "--no-color", "--no-decorate", "--format=%h %s", "-10", $"{identity.Local}..{identity.Remote}"], token).ConfigureAwait(false);
        var warning = removed.Length == 0 ? string.Empty : $"\n\nLeaving this branch (up to 10 shown)\n{removed}";
        var preview = new ReviewLease(
            identity.Branch,
            identity.Local,
            identity.Remote,
            DescribeDestination(identity.Url),
            $"Remote-only commits  {totals[0]}\nLocal-only commits   {totals[1]}{warning}");
        _reviews.Add(preview, identity);
        return preview;
    }

    /// <summary>Consumes a review and pushes only its literal commit to its literal branch with an explicit lease.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="preview">The previously displayed review.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The completed update.</returns>
    /// <exception cref="InvalidOperationException">The review or destination is unsafe or stale.</exception>
    internal static async Task PushAsync(string root, ReviewLease preview, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!_reviews.TryGetValue(preview, out var expected) || !_reviews.Remove(preview))
        {
            throw new InvalidOperationException("Create and review a fresh force-with-lease preview before pushing.");
        }

        var current = await InspectAsync(root, token).ConfigureAwait(false);
        if (expected != current)
        {
            throw new InvalidOperationException("The checkout or destination changed. Review a fresh preview.");
        }

        string[] arguments =
        [
            "-c", "push.followTags=false", "-c", "push.recurseSubmodules=no", "push", "--no-follow-tags", "--recurse-submodules=no",
            $"--force-with-lease=refs/heads/{expected.Branch}:{expected.Remote}", "--", expected.Url, $"{expected.Local}:refs/heads/{expected.Branch}",
        ];
        await GitPublication.VerifyAsync(root, expected.Remote, expected.Local, token).ConfigureAwait(false);
        _ = (await Git.PublishAsync(root, arguments, token).ConfigureAwait(false)).Require();
    }

    /// <summary>Checks identity, routing, protected refs, and live tracking freshness.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The checked identity.</returns>
    /// <exception cref="InvalidOperationException">A protected or stale branch was selected.</exception>
    private static async Task<Identity> InspectAsync(string root, CancellationToken token)
    {
        var path = await ReadAsync(root, [Revision, "--show-toplevel"], token).ConfigureAwait(false);
        var branch = await ReadAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], token).ConfigureAwait(false);
        if (branch is "main" or "master")
        {
            throw new InvalidOperationException("Protected branches cannot be force pushed.");
        }

        var url = await DestinationAsync(root, token).ConfigureAwait(false);
        var remoteName = await ReadAsync(root, [Config, "--get", $"branch.{branch}.remote"], token).ConfigureAwait(false);
        var merge = await ReadAsync(root, [Config, "--get", $"branch.{branch}.merge"], token).ConfigureAwait(false);
        var upstream = await ReadAsync(root, [Revision, "--symbolic-full-name", "@{upstream}"], token).ConfigureAwait(false);
        if (remoteName != Origin || merge != $"refs/heads/{branch}" || upstream != $"refs/remotes/origin/{branch}")
        {
            throw new InvalidOperationException("Track the exact same-name origin branch before reviewing.");
        }

        var live = await ReadAsync(root, ["ls-remote", "--symref", "--", url, "HEAD", $"refs/heads/{branch}"], token).ConfigureAwait(false);
        var remote = RemoteHead(live, branch);
        var tracking = await ReadAsync(root, [Revision, "--verify", $"refs/remotes/origin/{branch}^{{commit}}"], token).ConfigureAwait(false);
        if (remote.Length == 0 || remote != tracking)
        {
            throw new InvalidOperationException("Origin tracking is missing or stale. Fetch and review again.");
        }

        var local = await ReadAsync(root, [Revision, "--verify", "HEAD^{commit}"], token).ConfigureAwait(false);
        return new(Path.GetFullPath(path), branch, local, remote, url);
    }

    /// <summary>Requires an unambiguous destination without custom push routing.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The single origin URL.</returns>
    /// <exception cref="InvalidOperationException">Push routing is ambiguous or unsafe.</exception>
    private static async Task<string> DestinationAsync(string root, CancellationToken token)
    {
        const string Pattern = "^(url\\..*\\.(insteadof|pushinsteadof)|remote\\.origin\\.(mirror|push|receivepack)|push\\.pushoption|remote\\.pushdefault|branch\\..*\\.pushremote)$";
        var dangerous = await Git.RunAsync(root, [Config, "--get-regexp", Pattern], token).ConfigureAwait(false);
        if (dangerous.Code != 1)
        {
            throw new InvalidOperationException("Remove custom push routing, mirror, receive-pack, or push-option settings before reviewing.");
        }

        var urls = (await ReadAsync(root, ["remote", "get-url", "--push", "--all", Origin], token).ConfigureAwait(false)).Split('\n');
        var fetchUrls = (await ReadAsync(root, ["remote", "get-url", "--all", Origin], token).ConfigureAwait(false)).Split('\n');
        if (urls.Length != 1 || fetchUrls.Length != 1 || urls[0] != fetchUrls[0] || string.IsNullOrWhiteSpace(urls[0]) || urls[0].StartsWith('-'))
        {
            throw new InvalidOperationException("Origin must have exactly one identical fetch and push destination.");
        }

        return urls[0];
    }

    /// <summary>Reads a live branch commit while excluding the remote default branch.</summary>
    /// <param name="live">The remote advertisement.</param>
    /// <param name="branch">The reviewed branch.</param>
    /// <returns>The remote commit or empty if missing.</returns>
    /// <exception cref="InvalidOperationException">The remote default is unknown or selected.</exception>
    private static string RemoteHead(string live, string branch)
    {
        var knownDefault = false;
        var remote = string.Empty;
        var suffix = $"\trefs/heads/{branch}";
        foreach (var line in live.Split('\n'))
        {
            if (line == $"ref: refs/heads/{branch}\tHEAD")
            {
                throw new InvalidOperationException("The remote default branch cannot be force pushed.");
            }

            knownDefault |= line.StartsWith("ref: refs/heads/", StringComparison.Ordinal) && line.EndsWith("\tHEAD", StringComparison.Ordinal);
            if (line.EndsWith(suffix, StringComparison.Ordinal))
            {
                remote = line.Split('\t')[0];
            }
        }

        return knownDefault ? remote : throw new InvalidOperationException("The remote default branch must be known before reviewing.");
    }

    /// <summary>Describes a destination without URL credentials, queries, fragments, or local parent folders.</summary>
    /// <param name="url">The private origin URL.</param>
    /// <returns>The credential-free host and repository, or local repository name.</returns>
    private static string DescribeDestination(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return uri.IsFile
                ? $"local: {Path.GetFileName(uri.LocalPath.TrimEnd('/', '\\'))}"
                : uri.Host + uri.AbsolutePath;
        }

        var separator = url.IndexOf(':', StringComparison.Ordinal);
        if (separator > 0)
        {
            var host = url[..separator];
            var user = host.LastIndexOf('@');
            return $"{host[(user + 1)..]}/{url[(separator + 1)..].Split('?', '#')[0]}";
        }

        return $"local: {Path.GetFileName(url.TrimEnd('/', '\\'))}";
    }

    /// <summary>Reports generic failures so remote URLs and credentials never enter review errors.</summary>
    /// <param name="root">The checkout.</param>
    /// <param name="args">The Git arguments.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The successful output.</returns>
    /// <exception cref="InvalidOperationException">Git failed.</exception>
    private static async Task<string> ReadAsync(string root, string[] args, CancellationToken token)
    {
        var result = await Git.RunAsync(root, args, token).ConfigureAwait(false);
        return result.IsSuccess
            ? result.Output.TrimEnd('\r', '\n')
            : throw new InvalidOperationException("The guarded Git operation failed. Check the branch, origin and tracking state, then review again.");
    }

    /// <summary>The private routing and repository identity bound to a review.</summary>
    /// <param name="Root">The canonical checkout path.</param>
    /// <param name="Branch">The reviewed branch.</param>
    /// <param name="Local">The local commit.</param>
    /// <param name="Remote">The expected remote commit.</param>
    /// <param name="Url">The private destination URL.</param>
    private sealed record Identity(string Root, string Branch, string Local, string Remote, string Url);
}
