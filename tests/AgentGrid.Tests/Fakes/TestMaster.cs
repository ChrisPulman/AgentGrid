// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Updates;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;

namespace AgentGrid.Tests.Fakes;

/// <summary>Connects to a node as a master does.</summary>
internal sealed class TestMaster : IAsyncDisposable
{
    /// <summary>The subscriptions.</summary>
    private readonly MultipleDisposable _subscriptions;

    /// <summary>Initializes a new instance of the <see cref="TestMaster"/> class.</summary>
    /// <param name="endpoint">The node.</param>
    /// <param name="search">Finds the node again, or <see langword="null"/>.</param>
    public TestMaster(NodeEndpoint endpoint, INodeSearch? search = null)
    {
        Link = new(endpoint, Observer, TimeProvider.System, search);
        _subscriptions = new(
            Link.Link.Subscribe(value => State = value),
            Link.Catalog.Subscribe(value => Catalog = value),
            Link.Status.Subscribe(value => Status = value),
            Link.Update.Subscribe(value => Update = value),
            Link.Limits.Subscribe(value => Limits = value));
        Link.Start();
    }

    /// <summary>Gets what the runs reported.</summary>
    public RecordingObserver Observer { get; } = new();

    /// <summary>Gets the link.</summary>
    public NodeLink Link { get; }

    /// <summary>Gets the link's state.</summary>
    public LinkStatus State { get; private set; }

    /// <summary>Gets the agents.</summary>
    public AgentInstallation[] Catalog { get; private set; } = [];

    /// <summary>Gets the load.</summary>
    public NodeStatus Status { get; private set; }

    /// <summary>Gets how far the update of the node is.</summary>
    public UpdateStatus Update { get; private set; } = UpdateStatus.None;

    /// <summary>Gets the limits in force.</summary>
    public NodeLimits? Limits { get; private set; }

    /// <summary>Gets or sets the host at which the user sits, as this master says.</summary>
    public Guid MasterHostId { get; set; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _subscriptions.Dispose();
        await Link.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Waits until the node has listed its agents.</summary>
    /// <returns>A task that ends when it has.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReadyAsync() => ReadyAsync(AgentKind.Claude, Wait.Patience);

    /// <summary>Waits until an agent is ready.</summary>
    /// <param name="kind">The agent product.</param>
    /// <param name="patience">How long to wait.</param>
    /// <returns>A task that ends when the agent has told its models.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReadyAsync(AgentKind kind, TimeSpan patience) => Wait.UntilAsync(() => Array.Exists(Catalog, agent => agent.Kind == kind && agent.IsUsable), patience);

    /// <summary>Starts a run.</summary>
    /// <param name="prompt">The task.</param>
    /// <param name="permission">The access to ask for.</param>
    /// <returns>The run.</returns>
    internal Guid Start(string prompt, PermissionLevel permission = PermissionLevel.Supervised)
    {
        var request = new RunRequest(Guid.NewGuid(), Catalog[0].Id, "Tester", FakeDriver.Model, string.Empty, permission, string.Empty, string.Empty, prompt, string.Empty, Guid.Empty, 0);
        _ = Link.StartRun(request with { MasterHostId = MasterHostId });
        return request.RunId;
    }

    /// <summary>Waits until a run has a phase.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="phase">The phase.</param>
    /// <returns>A task that ends when it has.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReachAsync(Guid runId, RunPhase phase) => Wait.UntilAsync(() => Observer.GetPhase(runId) == phase);
}
