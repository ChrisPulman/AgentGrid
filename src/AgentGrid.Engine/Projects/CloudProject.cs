// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>
/// The project of a run whose agent works in the cloud. Such an agent only sees what is in the repository on the server.
/// AgentGrid never pushes the user's work to make it visible. What the agent pushes is merged into the folder of the run.
/// </summary>
/// <param name="Root">The top folder of the copy on this host.</param>
/// <param name="Repository">The owner and the name on GitHub, or an empty string for another server.</param>
/// <param name="Branch">A branch on the server with the state of the folder, or an empty string when a conversation goes on.</param>
/// <param name="Start">The commit the work starts from.</param>
internal sealed record CloudProject(string Root, string Repository, string Branch, string Start)
{
    /// <summary>The name of the server in the settings of the repository.</summary>
    private const string Origin = "origin";

    /// <summary>The names under which the last state of each conversation is kept.</summary>
    private const string Prefix = "refs/agentgrid-cloud/";

    /// <summary>The start of the full name of a branch.</summary>
    private const string Heads = "refs/heads/";

    /// <summary>Keeps Git from writing more than the answer.</summary>
    private const string Quiet = "--quiet";

    /// <summary>The start of the options that list the branches of a server.</summary>
    private static readonly string[] _list = ["ls-remote", "--heads", Origin];

    /// <summary>Gets the hosted run responsible for an applied branch.</summary>
    private OriginActor? Actor { get; init; }

    /// <summary>Opens the project of a run.</summary>
    /// <param name="request">The run.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The project.</returns>
    /// <exception cref="InvalidOperationException">The agent in the cloud cannot see the project as it is here.</exception>
    internal static async Task<CloudProject> OpenAsync(RunRequest request, CancellationToken cancellationToken)
    {
        var root = await Projects.Repository.FindRootAsync(request.WorkingDirectory, cancellationToken).ConfigureAwait(false);
        var remote = root.Length > 0 ? await Projects.Repository.FindRemoteAsync(root, cancellationToken).ConfigureAwait(false) : string.Empty;
        if (remote.Length == 0)
        {
            throw new InvalidOperationException("An agent in the cloud needs a project with a repository on GitHub. Open one, or publish this project first.");
        }

        var repository = ReadName(remote);
        var actor = new OriginActor(request.TaskId, request.RunId, $"{request.AgentName} · {request.InstallationId}");
        if (request.SessionId.Length > 0)
        {
            var last = await Git.RunAsync(root, ["rev-parse", "--verify", Quiet, CreateName(request.SessionId)], cancellationToken).ConfigureAwait(false);
            if (last.IsSuccess)
            {
                return new(root, repository, string.Empty, last.Output.Trim()) { Actor = actor };
            }
        }

        // The copy of a run has the state of the folder in a commit of its own, which follows the one of the user.
        var found = await Git.RunAsync(root, ["rev-parse", "--verify", Quiet, request.ProjectId == Guid.Empty ? "HEAD" : "HEAD^"], cancellationToken).ConfigureAwait(false);
        if (!found.IsSuccess)
        {
            throw new InvalidOperationException("An agent in the cloud needs a project with at least one commit and its complete history. Commit and push, or run git fetch --unshallow.");
        }

        var start = found.Output.Trim();
        var now = await Snapshot.RecordAsync(root, string.Empty, cancellationToken).ConfigureAwait(false);
        var changes = await Snapshot.CompareAsync(root, start, now, cancellationToken).ConfigureAwait(false);
        var branch = changes.Count == 0 ? FindBranch(await Git.ReadAsync(root, _list, cancellationToken).ConfigureAwait(false), start) : string.Empty;
        return branch.Length > 0
            ? new CloudProject(root, repository, branch, start) { Actor = actor }
            : throw new InvalidOperationException(
                "An agent in the cloud only sees what is on GitHub, and this project has changes that are not there. Commit and push them first, or use an agent on a computer.");
    }

    /// <summary>Reads the owner and the name of a repository on GitHub.</summary>
    /// <param name="address">The address of the repository.</param>
    /// <returns>The two with a slash, or an empty string for another server.</returns>
    internal static string ReadName(string address)
    {
        const string Server = "github.com";
        var place = address.IndexOf(Server, StringComparison.OrdinalIgnoreCase);
        if (place < 0 || (place > 0 && address[place - 1] is not ('/' or '@')))
        {
            return string.Empty;
        }

        var name = address[(place + Server.Length)..].Trim(':', '/');
        name = name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? name[..^".git".Length] : name;
        return name.AsSpan().Count('/') == 1 ? name : string.Empty;
    }

    /// <summary>Merges a branch from the server into the folder.</summary>
    /// <param name="branch">The branch that the agent has pushed.</param>
    /// <param name="session">The conversation, which starts from this state the next time.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What changed, or an empty string when there is no such branch.</returns>
    internal async Task<string> MergeAsync(string branch, string session, CancellationToken cancellationToken)
    {
        var name = CreateName(session);
        var found = await Git.ReadAsync(Root, [.. _list, Heads + branch], cancellationToken).ConfigureAwait(false);
        if (found.Length == 0)
        {
            return string.Empty;
        }

        _ = await Git.ReadAsync(Root, ["fetch", Quiet, "--no-tags", "--no-write-fetch-head", Origin, $"+{Heads}{branch}:{name}"], cancellationToken).ConfigureAwait(false);
        return await Merging.MergeAsync(Root, $"merge-{Guid.NewGuid():N}", Start, name, cancellationToken, Actor).ConfigureAwait(false);
    }

    /// <summary>Creates the name under which the last state of a conversation is kept.</summary>
    /// <param name="session">The conversation.</param>
    /// <returns>The name.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static string CreateName(string session) => Prefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(session)));

    /// <summary>Finds a branch that is at a commit.</summary>
    /// <param name="list">The commits and names of the branches.</param>
    /// <param name="commit">The commit.</param>
    /// <returns>The branch, or an empty string. The main one comes first.</returns>
    private static string FindBranch(string list, string commit)
    {
        var found = string.Empty;
        foreach (var line in list.Split('\n'))
        {
            var place = line.IndexOf(Heads, StringComparison.Ordinal);
            if (place < 0 || !line.StartsWith(commit, StringComparison.Ordinal))
            {
                continue;
            }

            var name = line[(place + Heads.Length)..];
            found = found.Length == 0 || name is "main" or "master" ? name : found;
        }

        return found;
    }
}
