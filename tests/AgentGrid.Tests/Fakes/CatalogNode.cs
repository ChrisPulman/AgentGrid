// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Tests.Fakes;

/// <summary>Runs a real host with several agents, and a master that is connected to it.</summary>
internal sealed class CatalogNode : IAsyncDisposable
{
    /// <summary>Allows two agents and otherwise never holds back.</summary>
    private static readonly NodeLimits _limits = new(2, 100, 0, 1, PermissionLevel.AutoEdit);

    /// <summary>The host's folder.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The host's settings.</summary>
    private readonly NodeSettings _settings;

    /// <summary>The host.</summary>
    private readonly NodeHost _host;

    /// <summary>Initializes a new instance of the <see cref="CatalogNode"/> class.</summary>
    /// <param name="driver">Plays the agents.</param>
    /// <param name="name">The name of the host.</param>
    /// <param name="agents">The names of the agents.</param>
    /// <param name="install">Installs a missing agent, or <see langword="null"/> when no test asks for that.</param>
    public CatalogNode(CatalogDriver driver, string name, string[] agents, Func<AgentPackage, CancellationToken, Task>? install = null)
    {
        var list = Array.ConvertAll(agents, agent => new LocalAgent { Kind = driver.Kind, Name = agent, Path = "fake" });
        _settings = new() { Name = name, Port = 0, DefaultFolder = _folder.Path, Limits = _limits, Agents = list, AllowsInstalls = true };
        new NodeStore(_folder.Path).SaveSettings(_settings);
        _host = NodeHost.TryStart(_folder.Path, [driver], new(install ?? (static (_, _) => Task.CompletedTask)), new FakeSampler())!;
        Master = new(_host.Endpoint);
    }

    /// <summary>Gets the master.</summary>
    public TestMaster Master { get; }

    /// <summary>Gets the host's files.</summary>
    public NodeStore Store => new(_folder.Path);

    /// <summary>Gets how to reach the host.</summary>
    public NodeEndpoint Endpoint => _host.Endpoint;

    /// <summary>Gets the host as a grid knows it.</summary>
    public GridHost Host => new(_settings.Id, _settings.Name, Endpoint.Hosts, Endpoint.Port, Endpoint.Fingerprint);

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Master.DisposeAsync().ConfigureAwait(false);
        await _host.DisposeAsync().ConfigureAwait(false);
        _folder.Dispose();
    }

    /// <summary>Gives a task to the host. Each of its agents may lead it, in their order.</summary>
    /// <param name="prompt">What the user asks for.</param>
    /// <returns>The task.</returns>
    internal Guid Start(string prompt)
    {
        var nodes = Array.ConvertAll(
            Master.Catalog,
            agent => new NodeProfile(_settings.Id, agent.Id, agent.Name, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty));
        var request = new TaskRequest(Guid.NewGuid(), prompt, nodes, [], string.Empty, string.Empty);
        _ = Master.Link.StartTask(request);
        return request.TaskId;
    }
}
