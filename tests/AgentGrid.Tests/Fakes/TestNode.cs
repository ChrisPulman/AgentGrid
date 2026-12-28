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

    /// <summary>Reads the load of the host.</summary>
    private readonly FakeSampler _sampler;

    /// <summary>The host.</summary>
    private NodeHost _host;

    /// <summary>How often the node has called its user.</summary>
    private int _calls;

    /// <summary>Initializes a new instance of the <see cref="TestNode"/> class.</summary>
    /// <param name="name">The host's name.</param>
    /// <param name="skills">The skills of its agent.</param>
    public TestNode(string name = "Host", params SkillInfo[] skills)
        : this(new FakeSampler(), name, skills)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TestNode"/> class with a load.</summary>
    /// <param name="sampler">Reads the load of the host.</param>
    /// <param name="name">What the host is called.</param>
    /// <param name="skills">What its agent can do.</param>
    public TestNode(FakeSampler sampler, string name, params SkillInfo[] skills)
        : this(sampler, name, AgentKind.Claude, false, skills)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="TestNode"/> class for a scripted provider route.</summary>
    /// <param name="sampler">Reads the load of the host.</param>
    /// <param name="name">What the host is called.</param>
    /// <param name="kind">The provider identity.</param>
    /// <param name="isCloud">Whether the provider uses the cloud route.</param>
    /// <param name="skills">What its agent can do.</param>
    public TestNode(FakeSampler sampler, string name, AgentKind kind, bool isCloud, params SkillInfo[] skills)
    {
        _sampler = sampler;
        Driver.Kind = kind;
        Driver.IsCloud = isCloud;
        Driver.Skills.AddRange(skills);
        Store = new(_folder.Path);
        LocalAgent[] agents = [new() { Kind = kind, Name = $"Agent of {name}", Path = "fake", Cloud = isCloud ? "scripted-cloud" : string.Empty }];
        Settings = new() { Name = name, Port = 0, DefaultFolder = _folder.Path, Limits = _limits, Agents = agents, Orchestrator = _options };
        Store.SaveSettings(Settings);
        _host = NodeHost.TryStart(_folder.Path, [Driver], sampler: _sampler)!;
        _host.CallUser = () => Interlocked.Increment(ref _calls);
        Relay = new(_host.Endpoint.Port);
    }

    /// <summary>Gets the host's folder.</summary>
    public string Folder => _folder.Path;

    /// <summary>Gets the host's files.</summary>
    public NodeStore Store { get; }

    /// <summary>Gets the host's settings.</summary>
    public NodeSettings Settings { get; }

    /// <summary>Gets what reads the load of the host.</summary>
    public FakeSampler Sampler => _sampler;

    /// <summary>Gets the fake agent.</summary>
    public FakeDriver Driver { get; } = new();

    /// <summary>Gets the network between this host and the others.</summary>
    public TcpRelay Relay { get; }

    /// <summary>Gets the host's address.</summary>
    public NodeEndpoint Endpoint => _host.Endpoint;

    /// <summary>Gets how often the node has called its user.</summary>
    public int Calls => Volatile.Read(ref _calls);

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
        _host = NodeHost.TryStart(_folder.Path, [Driver], sampler: _sampler)!;
        _host.CallUser = () => Interlocked.Increment(ref _calls);
        Relay.Target = _host.Endpoint.Port;
    }
}
