// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Tests;

/// <summary>Tests that the first orchestrator's host goes on with scheduled and queued tasks while no master is there.</summary>
internal sealed class AbsenceTests
{
    /// <summary>The name of the host.</summary>
    private const string Host = "Studio PC";

    /// <summary>The master of the tests without a connection.</summary>
    private const string Master = "master";

    /// <summary>An agent.</summary>
    private const string Agent = "agent";

    /// <summary>The first prompt.</summary>
    private const string First = "first";

    /// <summary>The second prompt.</summary>
    private const string Second = "second";

    /// <summary>The third prompt.</summary>
    private const string Third = "third";

    /// <summary>The number of these prompts.</summary>
    private const int All = 3;

    /// <summary>A moment that lets a master go before a task is due.</summary>
    private static readonly TimeSpan _soon = TimeSpan.FromSeconds(3);

    /// <summary>The nodes that lead.</summary>
    private static readonly int[] _first = [0];

    /// <summary>A scheduled task starts without a master, once, and the next master learns about it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ScheduleRunsWithoutAMaster()
    {
        await using var grid = await TestGrid.StartAsync(Host);
        var (master, node) = (grid.Masters[0], grid.Nodes[0]);
        var task = new ScheduledTask(Guid.NewGuid(), First, ScheduleRepeat.Daily, TimeProvider.System.GetLocalNow().DateTime) { Next = TimeProvider.System.GetUtcNow() + _soon };
        var profile = grid.Profile(0);
        await Assert.That(master.Link.KeepsAgenda).IsTrue();
        await Assert.That(master.Link.SetAgenda(CreateAgenda([task], profile))).IsTrue();
        await Wait.UntilAsync(() => node.Store.LoadAgendas().Count == 1);
        await master.DisposeAsync();
        _ = grid.Masters.Remove(master);
        await node.RestartAsync();
        await Wait.UntilAsync(() => node.Driver.Requests.Count == 1);
        await Assert.That(node.Driver.Requests.ToArray()[0].Prompt).Contains(First);

        await using var next = new TestMaster(node.Endpoint);
        await next.ReadyAsync();
        var known = (StateSignal<ScheduledTask[]?>)next.Link.Agenda;
        await Wait.UntilAsync(() => known.Value is [{ Last: not null }]);
        await Assert.That(known.Value![0].Next!.Value).IsGreaterThan(TimeProvider.System.GetUtcNow());

        // The master looked at its list before the task ran. It does not start again.
        _ = next.Link.SetAgenda(CreateAgenda([task], profile));
        await Task.Delay(TimeSpan.FromSeconds(1));
        foreach (var (_, saved) in node.Store.LoadAgendas())
        {
            await Assert.That(saved.Tasks[0].Last).IsNotNull();
        }

        _ = next.Link.SetAgenda(new([], [], [], [], Guid.Empty, string.Empty));
        await Wait.UntilAsync(() => node.Store.LoadAgendas().Count == 0);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
    }

    /// <summary>The queue goes on in the same conversation without a master, also after a restart of the host.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task QueueRunsWithoutAMaster()
    {
        await using var grid = await TestGrid.StartAsync(Host);
        var (master, node) = (grid.Masters[0], grid.Nodes[0]);
        node.Driver.IsStuck = true;
        var id = grid.Start(First, _first, []);
        await Wait.UntilAsync(() => node.Driver.Requests.Count == 1);
        master.Link.SetQueue(new(id, [new(id, Second), new(id, Third) { IsGoal = true }]));
        await Wait.UntilAsync(() => node.Store.LoadQueues().Count == 1);
        await master.DisposeAsync();
        _ = grid.Masters.Remove(master);
        node.Driver.IsStuck = false;
        await node.RestartAsync();
        await Wait.UntilAsync(() => node.Driver.Requests.Count > All);
        RunRequest[] turns = [.. node.Driver.Requests];
        await Assert.That(turns[All - 1].Prompt).Contains(Second);
        await Assert.That(turns[All].Prompt).Contains(Third);
        await Assert.That(turns[All].SessionId).IsNotEmpty();
        await Assert.That(node.Store.LoadQueues()).IsEmpty();
    }

    /// <summary>A question calls the user when no master shows it, and only once.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task QuestionCallsTheUser()
    {
        await using var grid = await TestGrid.StartAsync(Host);
        var (master, node) = (grid.Masters[0], grid.Nodes[0]);
        node.Driver.Answers.Enqueue("```agentgrid\n{\"questions\":[{\"question\":\"Which color?\",\"options\":[{\"label\":\"Red\"}]}]}\n```");
        _ = grid.Start(First, _first, []);
        await Wait.UntilAsync(() => master.Observer.Approval > 0);
        await Task.Delay(_soon);
        await Assert.That(node.Calls).IsEqualTo(0);
        await master.DisposeAsync();
        _ = grid.Masters.Remove(master);
        await node.RestartAsync();
        await Wait.UntilAsync(() => node.Calls == 1);
        await Task.Delay(_soon);
        await Assert.That(node.Calls).IsEqualTo(1);
    }

    /// <summary>The window shows what has happened while it was closed.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task WindowCatchesUp() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using (var main = CreateMain(store, node, themes))
        {
            await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
            await Assert.That(main.DutyTitle).StartsWith(Host);
            node.Driver.IsStuck = true;
            main.Ask(First);
            await Wait.UntilAsync(() => node.Driver.Requests.Count == 1);
            foreach (var prompt in (string[])[Second, Third])
            {
                main.Composer.Prompt = prompt;
                main.Selected = main.Threads[0];
                await main.QueueAsync();
            }

            await Wait.UntilAsync(() => node.Store.LoadQueues() is { Count: 1 } queues && queues.TryGetValue(main.Threads[0].TaskId, out var queue) && queue.Length == All - 1);
            var task = new ScheduledTask(Guid.NewGuid(), "planned", ScheduleRepeat.Once, TimeProvider.System.GetLocalNow().DateTime) { Next = TimeProvider.System.GetUtcNow() + _soon };
            main.SaveSchedule([task], isChanged: true);
            await Wait.UntilAsync(() => node.Store.LoadAgendas().Count == 1);
        }

        node.Driver.IsStuck = false;
        await node.RestartAsync();
        await Wait.UntilAsync(() => node.Driver.Requests.Count == All + 1 + 1);
        await using var next = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => next.Threads.Count == All + 1);
        await Wait.UntilAsync(() => store.Load().Queue.Length == 0);
        await Wait.UntilAsync(() => next.Schedule.Items[0].Task is { Next: null, Last: not null });
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(All + 1 + 1);
    });

    /// <summary>A task waits with a reason when it cannot start, goes to the next orchestrator when the own agent is not ready, and needs a trusted master.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReasonsAreTold()
    {
        await using var node = new TestNode(Host);
        var time = new ManualTime();
        var started = new List<TaskRequest>();
        bool? isReady = null;
        var isTrusted = true;
        using var service = new ScheduleService(node.Store, node.Settings.Id, (request, _) => started.Add(request), _ => isReady, _ => isTrusted, time);
        var (own, other) = (CreateNode(node.Settings.Id), CreateNode(Guid.NewGuid()));
        var due = new ScheduledTask(Guid.NewGuid(), First, ScheduleRepeat.Daily, time.GetLocalNow().DateTime) { Next = time.GetUtcNow() };

        // The host has just started and does not know its agents.
        service.Set(Master, CreateAgenda([due], own));
        service.Check();
        await Assert.That(service.List(Master)[0].Problem).IsEmpty();
        isReady = false;
        service.Check();
        await Assert.That(service.List(Master)[0].Problem).Contains("orchestrator is ready");
        await Assert.That(started).IsEmpty();

        service.Set(Master, CreateAgenda([due], own, other));
        service.Check();
        await Assert.That(started).HasSingleItem();
        await Assert.That(started[0].Orchestrators).IsEquivalentTo([own, other]);
        var done = service.List(Master)[0];
        await Assert.That((done.Problem, done.Last)).IsEqualTo((string.Empty, time.GetUtcNow()));

        isReady = true;
        service.Set(Master, CreateAgenda([due with { Id = Guid.NewGuid(), ProjectId = Guid.NewGuid() }], own));
        service.Check();
        await Assert.That(service.List(Master)[0].Problem).Contains("not on the list");
        isTrusted = false;
        service.Check();
        await Assert.That(service.List(Master)).IsEmpty();
        await Assert.That(started).HasSingleItem();
    }

    /// <summary>The place of an orchestrator whose host is not there yet stays free.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FirstPlaceIsKept() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var probe = new TestMaster(node.Endpoint);
        await probe.ReadyAsync();
        var away = new SavedHost(Guid.NewGuid(), "Server", "127.0.0.1", 1, node.Endpoint.Fingerprint, Host);
        var setup = new NodeSetup(away.Id, Agent, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty, IsWorker: true, Rank: 1);
        var own = setup with { HostId = node.Settings.Id, InstallationId = probe.Catalog[0].Id, Rank = 1 + 1 };
        store.Save(new() { Hosts = [away], Nodes = [setup, own] });
        await using var main = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        await Assert.That(main.Orchestrators[0].Rank).IsEqualTo(1 + 1);
        await Assert.That(main.DutyTitle).StartsWith(away.Name);
        await Assert.That(Array.Find(store.Load().Nodes, item => item.HostId == away.Id)!.Rank).IsEqualTo(1);
    });

    /// <summary>A second start of the program calls the first one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SecondStartShowsTheFirst()
    {
        using var folder = new TestFolder();
        var shown = 0;
        using var first = SingleInstance.TryOpen(folder.Path, shows: true)!;
        var work = first.ListenAsync(() => Interlocked.Increment(ref shown));
        await Assert.That(SingleInstance.TryOpen(folder.Path, shows: true)).IsNull();
        await Wait.UntilAsync(() => Volatile.Read(ref shown) == 1);
        await Assert.That(SingleInstance.TryOpen(folder.Path, shows: false)).IsNull();
        first.Release();
        await work;
        using var next = SingleInstance.TryOpen(folder.Path, shows: true);
        await Assert.That(next).IsNotNull();
        await Assert.That(shown).IsEqualTo(1);
    }

    /// <summary>Creates a list of scheduled tasks as a master sends it.</summary>
    /// <param name="tasks">The tasks.</param>
    /// <param name="orchestrators">The orchestrators.</param>
    /// <returns>The list.</returns>
    private static Agenda CreateAgenda(ScheduledTask[] tasks, params NodeProfile[] orchestrators) =>
        new(tasks, orchestrators, [], [], Guid.Empty, TimeZoneInfo.Local.ToSerializedString());

    /// <summary>Creates an agent that can lead.</summary>
    /// <param name="hostId">Its host.</param>
    /// <returns>The agent.</returns>
    private static NodeProfile CreateNode(Guid hostId) => new(hostId, Agent, Agent, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);

    /// <summary>Creates a master for this machine.</summary>
    /// <param name="store">Keeps its settings.</param>
    /// <param name="node">The node of this machine.</param>
    /// <param name="themes">The theme.</param>
    /// <returns>The master.</returns>
    private static MainViewModel CreateMain(MasterStore store, TestNode node, ThemeService themes) =>
        new(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, Host, node.Endpoint), AvaloniaScheduler.Instance);
}
