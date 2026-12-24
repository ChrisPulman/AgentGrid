// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Tests.Fakes;

/// <summary>Runs a real host with a fake agent on a free port.</summary>
internal sealed class TestNode : IAsyncDisposable
{
    /// <summary>Allows two agents and otherwise never holds back.</summary>
    private static readonly NodeLimits _limits = new(2, 100, 0, 1, PermissionLevel.AutoEdit);

    /// <summary>Notices lost hosts quickly.</summary>
    private static readonly OrchestratorOptions _options = new() { UnreachableSeconds = 7, TakeoverSeconds = 1 };

    /// <summary>The host's folder.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>The host.</summary>
    private NodeHost _host;

    /// <summary>Initializes a new instance of the <see cref="TestNode"/> class.</summary>
    /// <param name="name">The host's name.</param>
    /// <param name="skills">The skills of its agent.</param>
    public TestNode(string name = "Host", params SkillInfo[] skills)
    {
        Driver.Skills.AddRange(skills);
        Store = new(_folder.Path);
        LocalAgent[] agents = [new() { Kind = AgentKind.Claude, Name = $"Agent of {name}", Path = "fake" }];
        Settings = new() { Name = name, Port = 0, DefaultFolder = _folder.Path, Limits = _limits, Agents = agents, Orchestrator = _options };
        Store.SaveSettings(Settings);
        _host = NodeHost.TryStart(_folder.Path, [Driver])!;
        Relay = new(_host.Endpoint.Port);
    }

    /// <summary>Gets the host's folder.</summary>
    public string Folder => _folder.Path;

    /// <summary>Gets the host's files.</summary>
    public NodeStore Store { get; }

    /// <summary>Gets the host's settings.</summary>
    public NodeSettings Settings { get; }

    /// <summary>Gets the fake agent.</summary>
    public FakeDriver Driver { get; } = new();

    /// <summary>Gets the network between this host and the others.</summary>
    public TcpRelay Relay { get; }

    /// <summary>Gets the host's address.</summary>
    public NodeEndpoint Endpoint => _host.Endpoint;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Relay.DisposeAsync().ConfigureAwait(false);
        await _host.DisposeAsync().ConfigureAwait(false);
        _folder.Dispose();
    }

    /// <summary>Stops the host and starts it again.</summary>
    /// <returns>A task that ends when the host runs again.</returns>
    internal async Task RestartAsync()
    {
        await _host.DisposeAsync().ConfigureAwait(false);
        _host = NodeHost.TryStart(_folder.Path, [Driver])!;
        Relay.Target = _host.Endpoint.Port;
    }
}
