// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using ReactiveUI.Primitives;

namespace AgentGrid.Node;

/// <summary>Creates an explicitly requested worktree through the paired node.</summary>
internal static class TaskWorktree
{
    /// <summary>The stable request identity.</summary>
    private const string IdOption = "--id";

    /// <summary>The source checkout on the node.</summary>
    private const string DirectoryOption = "--directory";

    /// <summary>The new checkout on the node.</summary>
    private const string TargetOption = "--target";

    /// <summary>The number of words in an option pair.</summary>
    private const int PairWords = 2;

    /// <summary>Validates worktree arguments before making a connection.</summary>
    /// <param name="args">Create followed by explicit option pairs.</param>
    /// <returns>The stable identity and host operation.</returns>
    /// <exception cref="ArgumentException">The request is incomplete or invalid.</exception>
    internal static (Guid Id, ProjectCommand Command) Parse(string[] args)
    {
        if (args.Length == 0 || args[0] != "create")
        {
            throw new ArgumentException("Use task worktree create --id <uuid> --directory <source> --target <new-folder>.");
        }

        var values = ReadValues(args);
        const int required = 3;
        if (values.Count != required || !Guid.TryParse(values.GetValueOrDefault(IdOption), out var id) || id == Guid.Empty
            || !HostPath(values.GetValueOrDefault(DirectoryOption)) || !HostPath(values.GetValueOrDefault(TargetOption)))
        {
            throw new ArgumentException("Supply a nonempty UUID and absolute source and target folders on the paired node.");
        }

        var identity = id.ToString("N");
        var command = new ProjectCommand(ProjectAction.CreateWorktree, values[DirectoryOption]) { Name = $"agentgrid/branch-{identity}", Target = values[TargetOption], Text = identity };
        return (id, command);
    }

    /// <summary>Creates or confirms the same authorized checkout on the host.</summary>
    /// <param name="endpoint">The pinned paired host.</param>
    /// <param name="args">Create and its options.</param>
    /// <param name="output">The JSON response destination.</param>
    /// <param name="cancellationToken">Stops waiting without removing a checkout.</param>
    /// <returns>Zero on success or one when the host refuses the operation.</returns>
    /// <exception cref="IOException">The host is unavailable or incompatible.</exception>
    internal static async Task<int> RunAsync(NodeEndpoint endpoint, string[] args, TextWriter output, CancellationToken cancellationToken)
    {
        var (id, command) = Parse(args);
        await using var link = new NodeLink(endpoint, new TaskObservation(id, null), TimeProvider.System);
        var ready = new TaskCompletionSource<LinkState>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = link.Link.Subscribe(status =>
        {
            if (status.State is LinkState.Online or LinkState.Outdated or LinkState.Refused)
            {
                _ = ready.TrySetResult(status.State);
            }
        });
        link.Start();
        if (await ready.Task.WaitAsync(cancellationToken).ConfigureAwait(false) != LinkState.Online)
        {
            throw new IOException("Check pairing and update the worktree host.");
        }

        var answer = await HostCalls.RunProjectAsync(link, command, cancellationToken).ConfigureAwait(false);
        var refused = answer.Problem.Length > 0;
        await TaskOutput.WriteAsync(output, new(id, refused ? "refused" : "worktree", refused ? answer.Problem : answer.Folder), cancellationToken).ConfigureAwait(false);
        return refused ? Program.Failure : 0;
    }

    /// <summary>Reads unique explicit worktree option pairs.</summary>
    /// <param name="args">The create verb and its options.</param>
    /// <returns>The validated option names and values.</returns>
    /// <exception cref="ArgumentException">An option is unknown, duplicated or missing its value.</exception>
    private static Dictionary<string, string> ReadValues(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 1; index < args.Length; index += PairWords)
        {
            if (index + 1 >= args.Length || args[index] is not (IdOption or DirectoryOption or TargetOption)
                || !values.TryAdd(args[index], args[index + 1]))
            {
                throw new ArgumentException("Worktree options must be unique name and value pairs.");
            }
        }

        return values;
    }

    /// <summary>Accepts absolute POSIX or Windows host paths without resolving them on the client.</summary>
    /// <param name="path">The host path.</param>
    /// <returns>Whether its form can name an absolute folder.</returns>
    private static bool HostPath(string? path)
    {
        const int maximum = 4096;
        if (string.IsNullOrWhiteSpace(path) || path.Length > maximum)
        {
            return false;
        }

        foreach (var character in path)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        return path.StartsWith('/') || path.StartsWith("\\\\", StringComparison.Ordinal) || WindowsPath(path);
    }

    /// <summary>Checks the rooted drive form of a Windows host path.</summary>
    /// <param name="path">The nonempty host path.</param>
    /// <returns>Whether the path begins with a drive and separator.</returns>
    private static bool WindowsPath(string path) => path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';
}
