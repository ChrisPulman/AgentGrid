// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using ReactiveUI.Primitives;

namespace AgentGrid.Node;

/// <summary>Browses native workspace directories using the selected environment's paired connection.</summary>
internal static class WorkspaceCatalog
{
    /// <summary>Reads the current directory and its child projects.</summary>
    /// <param name="endpoint">Selected environment.</param>
    /// <param name="args">Optional native directory.</param>
    /// <param name="output">JSON response destination.</param>
    /// <param name="token">Stops discovery.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="ArgumentException">Invalid command syntax.</exception>
    internal static async Task<int> RunAsync(NodeEndpoint endpoint, string[] args, TextWriter output, CancellationToken token)
    {
        var path = args switch
        {
            [] => string.Empty,
            ["--directory", var folder] when !string.IsNullOrWhiteSpace(folder) => folder,
            _ => throw new ArgumentException("Use browse [--directory PATH].", nameof(args)),
        };
        var result = await ExecuteAsync(endpoint, Guid.NewGuid(), new(ProjectAction.Browse, path), token).ConfigureAwait(false);
        var answer = new ProjectAnswer { Folder = result.Folder, Entries = result.Entries, Problem = result.Problem };
        var json = JsonSerializer.Serialize(answer, ControlJsonContext.Default.ProjectAnswer);
        await output.WriteLineAsync(json.AsMemory(), token).ConfigureAwait(false);
        return result.Problem.Length == 0 ? 0 : Program.Failure;
    }

    /// <summary>Executes a native project command on a verified connection.</summary>
    /// <param name="endpoint">Selected environment.</param>
    /// <param name="id">Operation identifier.</param>
    /// <param name="command">Project operation.</param>
    /// <param name="cancellationToken">Command deadline.</param>
    /// <returns>The node's reply.</returns>
    /// <exception cref="IOException">The node rejected authentication or requires an update.</exception>
    internal static async Task<ProjectAnswer> ExecuteAsync(NodeEndpoint endpoint, Guid id, ProjectCommand command, CancellationToken cancellationToken)
    {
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
            throw new IOException("Check pairing and update the workspace host.");
        }

        return await HostCalls.RunProjectAsync(link, command, cancellationToken).ConfigureAwait(false);
    }
}
