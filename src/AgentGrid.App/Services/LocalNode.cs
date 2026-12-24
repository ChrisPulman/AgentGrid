// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.Services;

/// <summary>Connects to this machine's node. It runs inside this program unless it is installed as a service.</summary>
/// <param name="host">The node, or <see langword="null"/> when the service runs it.</param>
/// <param name="folder">The node's files.</param>
/// <param name="id">The node.</param>
/// <param name="name">The node's name.</param>
/// <param name="endpoint">How to reach the node.</param>
internal sealed class LocalNode(NodeHost? host, string folder, Guid id, string name, NodeEndpoint endpoint) : IAsyncDisposable
{
    /// <summary>Gets a value indicating whether the node stops together with this program.</summary>
    public bool IsEmbedded => host is not null;

    /// <summary>Gets the folder with the node's files.</summary>
    public string Folder => folder;

    /// <summary>Gets the node.</summary>
    public Guid Id => id;

    /// <summary>Gets the node's name.</summary>
    public string Name => name;

    /// <summary>Gets how to reach the node.</summary>
    public NodeEndpoint Endpoint => endpoint;

    /// <summary>Gets how the public registry of agents is loaded.</summary>
    public Func<CancellationToken, Task<List<RegistryAgent>>> LoadRegistry { get; init; } = AgentRegistry.LoadAsync;

    /// <summary>Gets what decides which programs start with this computer.</summary>
    public IStartup Startup { get; init; } = new SystemStartup();

    /// <summary>Gets the private network between computers in different places.</summary>
    public ITailnet Tailnet { get; init; } = new Tailscale();

    /// <summary>Gets what knows whether other computers can reach the node.</summary>
    public INetworkAccess Access { get; init; } = new SystemNetworkAccess();

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => host?.DisposeAsync() ?? ValueTask.CompletedTask;

    /// <summary>Finds the node that runs, or starts one.</summary>
    /// <returns>The node.</returns>
    internal static LocalNode Open()
    {
        var host = NodeHost.TryStart(AgentGridPaths.Node);
        var settings = new NodeStore(AgentGridPaths.Node).LoadSettings();
        return new(host, AgentGridPaths.Node, settings.Id, settings.Name, host?.Endpoint ?? NodeHost.ReadEndpoint(AgentGridPaths.Node));
    }
}
