// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Authentication;
using System.Text.Json;
using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Engine.Hosting;
using ReactiveUI.Primitives;

namespace AgentGrid.Node;

/// <summary>Loads explicit Master authority without using provider task credentials.</summary>
internal static class TerminalConnection
{
    /// <summary>The dedicated profile variable, separate from task automation.</summary>
    internal const string ProfileVariable = "AGENTGRID_TERMINAL_CONFIG";

    /// <summary>The largest credential profile.</summary>
    private const int MaximumProfileBytes = 64 * 1024;

    /// <summary>The greatest TCP port.</summary>
    private const int MaximumPort = 65_535;

    /// <summary>Loads a dedicated paired profile or an explicitly selected local owner.</summary>
    /// <param name="options">The validated authority selection.</param>
    /// <param name="cancellationToken">Stops profile reading.</param>
    /// <returns>The authenticated endpoint.</returns>
    /// <exception cref="ArgumentException">No Master profile is selected or its shape is invalid.</exception>
    internal static async Task<NodeEndpoint> LoadAsync(TerminalOptions options, CancellationToken cancellationToken)
    {
        if (options.UsesLocal)
        {
            return NodeHost.ReadEndpoint(AgentGridPaths.Node);
        }

        var path = options.Config.Length > 0 ? options.Config : Environment.GetEnvironmentVariable(ProfileVariable);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return await ReadProfileAsync(path, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Waits for a paired link without granting task or provider authority.</summary>
    /// <param name="link">The authenticated node link.</param>
    /// <param name="cancellationToken">Stops connection waiting.</param>
    /// <returns>The connection wait.</returns>
    /// <exception cref="IOException">The node rejected the Master or needs an update.</exception>
    /// <exception cref="AuthenticationException">The node rejects the paired terminal credentials.</exception>
    internal static async Task ReadyAsync(NodeLink link, CancellationToken cancellationToken)
    {
        var ready = new TaskCompletionSource<LinkState>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = link.Link.Subscribe(status =>
        {
            if (status.State is LinkState.Online or LinkState.Outdated or LinkState.Refused)
            {
                _ = ready.TrySetResult(status.State);
            }
        });
        link.Start();
        var state = await ready.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (state == LinkState.Refused)
        {
            throw new AuthenticationException("The node rejected the terminal Master profile.");
        }

        if (state != LinkState.Online)
        {
            throw new IOException("The node rejected the terminal Master profile or requires an update.");
        }
    }

    /// <summary>Reads only a bounded endpoint profile and validates all required fields.</summary>
    /// <param name="path">The explicit terminal credential file.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>The paired endpoint.</returns>
    /// <exception cref="ArgumentException">The profile is incomplete or too large.</exception>
    private static async Task<NodeEndpoint> ReadProfileAsync(string path, CancellationToken cancellationToken)
    {
        await using var source = File.OpenRead(path);
        if (source.Length > MaximumProfileBytes)
        {
            throw new ArgumentException("The terminal profile exceeds its size limit.");
        }

        var content = new byte[checked((int)source.Length)];
        await source.ReadExactlyAsync(content, cancellationToken).ConfigureAwait(false);
        var endpoint = JsonSerializer.Deserialize(content, TerminalJsonContext.Default.NodeEndpoint);
        if (endpoint?.Hosts is not { Length: > 0 } || Array.Exists(endpoint.Hosts, string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("The terminal profile needs paired host addresses.");
        }

        if (endpoint.Port is < 1 or > MaximumPort || string.IsNullOrWhiteSpace(endpoint.Fingerprint) || string.IsNullOrWhiteSpace(endpoint.Token))
        {
            throw new ArgumentException("The terminal profile needs a port, certificate fingerprint and Master token.");
        }

        return endpoint;
    }
}
