// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests orchestrators with several real hosts, fake agents and a network that can be cut.</summary>
internal sealed class OrchestratorTests
{
    /// <summary>A plan with two independent sub-tasks and one that needs both.</summary>
    private const string Plan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","prompt":"alpha"},{"id":"b","prompt":"beta"},{"id":"c","after":["a","b"],"prompt":"gamma"}]}""";

    /// <summary>A plan with one sub-task for the first worker.</summary>
    private const string SinglePlan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"alpha"}]}""";

    /// <summary>A plan whose sub-task asks for approval.</summary>
    private const string QuestionPlan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"ask"}]}""";

    /// <summary>A plan whose sub-task never ends.</summary>
    private const string EndlessPlan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","prompt":"wait"}]}""";

    /// <summary>A plan whose sub-task asks for approval on any node.</summary>
    private const string OwnQuestionPlan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","prompt":"ask"}]}""";

    /// <summary>What the first sub-task says.</summary>
    private const string FirstWord = "alpha";

    /// <summary>A task without sub-tasks.</summary>
    private const string Simple = "just answer";

    /// <summary>How masters see the first host while it leads.</summary>
    private const string NorthLeads = "Agent of North on North";

    /// <summary>How masters see the second host while it leads.</summary>
    private const string SouthLeads = "Agent of South on South";

    /// <summary>The name of the first host.</summary>
    private const string North = "North";

    /// <summary>The name of the second host.</summary>
    private const string South = "South";

    /// <summary>Shows that the orchestrator has seen the last sub-task of the plan.</summary>
    private const string LastResult = "# Result of c";

    /// <summary>The lane of the second sub-task, or of the second try.</summary>
    private const int SecondLane = 2;

    /// <summary>The first host leads.</summary>
    private static readonly int[] _first = [0];

    /// <summary>The second host helps.</summary>
    private static readonly int[] _second = [1];

    /// <summary>Both hosts may lead.</summary>
    private static readonly int[] _both = [0, 1];

    /// <summary>The tokens of one turn.</summary>
    private static readonly RunUsage _usage = new(100, 10);

    /// <summary>The tokens of two turns.</summary>
    private static readonly RunUsage _twoTurns = new(200, 20);

    /// <summary>An address at which nothing answers.</summary>
    private static readonly NodeEndpoint _nowhere = new(["127.0.0.1"], 1, "none", "none");

    /// <summary>Sub-tasks go to another host, build on each other, and their results reach the orchestrator.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WorkIsSharedWithAnotherHost()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        var observer = grid.Masters[0].Observer;

        var task = grid.Start(Plan, _first, _second);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);

        await Assert.That(observer.GetText(task)).Contains("FINAL").And.Contains(LastResult);
        await Assert.That(observer.GetText(task, 1)).IsEqualTo(FirstWord);
        await Assert.That(observer.GetLane(task, 1)!.Host).IsEqualTo(South);
        await Assert.That(grid.Nodes[1].Driver.Requests.ToArray()[^1].Prompt).Contains("gamma").And.Contains("beta");
    }

    /// <summary>An orchestrator without other nodes does everything itself.</summary>
    /// <param name="prompt">The task.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Simple)]
    [Arguments(Plan)]
    internal async Task OrchestratorWorksAlone(string prompt)
    {
        await using var grid = await TestGrid.StartAsync(North);

        var task = grid.Start(prompt, _first, []);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);

        await Assert.That(grid.Masters[0].Observer.GetText(task)).Contains(prompt == Plan ? LastResult : prompt);
    }

    /// <summary>A node that is out of usage loses its sub-task to another one, and the orchestrator is told.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsageLimitMovesTheSubTask()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        grid.Nodes[1].Driver.Failure = RunFailure.UsageLimit;
        var observer = grid.Masters[0].Observer;

        var task = grid.Start(SinglePlan, _first, _second);
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);

        await Assert.That(observer.GetFailure(task, 1)).IsEqualTo(RunFailure.UsageLimit);
        await Assert.That(observer.GetLane(task, SecondLane)!.Host).IsEqualTo(North);
        await Assert.That(observer.GetText(task)).Contains("usage limit reached, next try at");
        await Assert.That(grid.Masters[1].Catalog[0].IsAvailable(TimeProvider.System.GetUtcNow())).IsFalse();

        // The leader has to know where the files are that a node talks about.
        var prompts = Array.ConvertAll(grid.Nodes[0].Driver.Requests.ToArray(), static request => request.Prompt);
        await Assert.That(prompts[0]).Contains($"- me: Agent of North on this computer, {North}").And.Contains($"- n1: Agent of South on another computer, {South}");
        await Assert.That(prompts[^1]).Contains("# Result of a: a (by Agent of North on North)");
    }

    /// <summary>A node that cannot be reached for too long loses its sub-task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LostHostLosesTheSubTask()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        grid.Nodes[1].Driver.IsStuck = true;
        var observer = grid.Masters[0].Observer;

        var task = grid.Start(SinglePlan, _first, _second);
        await Wait.UntilAsync(() => observer.GetPhase(task, 1) == RunPhase.Running);
        grid.Nodes[1].Relay.Cut();
        await grid.Masters[0].ReachAsync(task, RunPhase.Completed);

        await Assert.That(observer.GetFailure(task, 1)).IsEqualTo(RunFailure.Unreachable);
        await Assert.That(observer.GetText(task, SecondLane)).IsEqualTo(FirstWord);
    }

    /// <summary>A host that gets another address in the middle of a sub-task keeps the sub-task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewAddressKeepsTheSubTask()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        var (master, observer) = (grid.Masters[0], grid.Masters[0].Observer);
        var task = grid.Start(QuestionPlan, _first, _second);
        await Wait.UntilAsync(() => observer.Approval > 0);

        // The next task looks at the list of hosts again.
        grid.Introduce("192.0.2.1", "127.0.0.1");
        var other = grid.Start(SinglePlan, _first, _second);
        await master.ReachAsync(other, RunPhase.Completed);
        await Assert.That(observer.GetLane(other, 1)!.Host).IsEqualTo(South);

        master.Link.ResolveApproval(task, observer.Approval, new(IsAllowed: true, []));
        await master.ReachAsync(task, RunPhase.Completed);
        await Assert.That(observer.GetText(task, 1)).IsEqualTo("allowed");
        await Assert.That(observer.GetLane(task, SecondLane)).IsNull();
    }

    /// <summary>The next orchestrator takes over when the first one is lost, and the first one steps back when it returns.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NextOrchestratorTakesOver()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        grid.Nodes[0].Driver.IsStuck = true;

        var task = grid.Start(Plan, _both, _both);
        await grid.Masters[0].ReachAsync(task, RunPhase.Running);
        await Wait.UntilAsync(() => !grid.Nodes[0].Driver.Requests.IsEmpty);
        await Assert.That(FindLeader(grid.Masters[0], task)).IsEqualTo(NorthLeads);
        grid.Nodes[0].Relay.Cut();
        grid.Nodes[1].Relay.Cut();
        await Wait.UntilAsync(() => Array.Exists(grid.Masters[1].Observer.Listed, run => run.RunId == task && run.Epoch == 1));
        await Assert.That(FindLeader(grid.Masters[1], task)).IsEqualTo(SouthLeads);
        _ = grid.Masters[1].Link.AttachRun(task, 0);
        await grid.Masters[1].ReachAsync(task, RunPhase.Completed);
        await Assert.That(grid.Masters[1].Observer.GetText(task)).Contains(LastResult);

        grid.Nodes[1].Relay.Restore();
        await grid.Masters[0].ReachAsync(task, RunPhase.Cancelled);
        await Assert.That(grid.Masters[0].Observer.GetMessage(task)).Contains("took over");
        await Wait.UntilAsync(() => FindLeader(grid.Masters[0], task).Length == 0);
    }

    /// <summary>An orchestrator that is out of usage hands the task to the next one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LimitedOrchestratorHandsOver()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        grid.Nodes[0].Driver.Failure = RunFailure.UsageLimit;

        var task = grid.Start(Plan, _both, _both);
        await Wait.UntilAsync(() => Array.Exists(grid.Masters[1].Observer.Listed, run => run.RunId == task));
        _ = grid.Masters[1].Link.AttachRun(task, 0);

        await grid.Masters[1].ReachAsync(task, RunPhase.Completed);
        await grid.Masters[0].ReachAsync(task, RunPhase.Cancelled);
        await Assert.That(FindLeader(grid.Masters[1], task)).IsEqualTo(SouthLeads);
        await Wait.UntilAsync(() => FindLeader(grid.Masters[0], task).Length == 0);
    }

    /// <summary>The masters see the new leader when another agent of the same host takes over, and the tokens of both count.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NextAgentOfTheHostTakesOver()
    {
        const string One = "One";
        var isLimited = false;
        var driver = new CatalogDriver
        {
            Outcome = request => isLimited && request.AgentName == One ? RunOutcome.NoUsage("It is used up.", AccountState.UsedUpForNow, 0) : RunOutcome.Success,
            Usage = _usage,
        };
        await using var node = new CatalogNode(driver, North, [One, "Two"]);
        await Wait.UntilAsync(() => node.Master.Catalog.Length > 1 && Array.TrueForAll(node.Master.Catalog, static agent => agent.IsUsable));
        var task = node.Start(OwnQuestionPlan);
        await Wait.UntilAsync(() => node.Master.Observer.Approval > 0);
        await Assert.That(FindLeader(node.Master, task)).IsEqualTo("One on North");

        isLimited = true;
        node.Master.Link.ResolveApproval(task, node.Master.Observer.Approval, new(IsAllowed: true, []));
        await node.Master.ReachAsync(task, RunPhase.Completed);
        await Assert.That(FindLeader(node.Master, task)).IsEqualTo("Two on North");
        await Assert.That(node.Master.Observer.GetText(task)).Contains("[New orchestrator]").And.Contains("# Result of a: a (by One on North)");
        await Assert.That(node.Master.Observer.Usage).IsEqualTo(_twoTurns);
    }

    /// <summary>The tokens of an orchestrator grow with each of its turns.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TokensOfAllTurnsCount()
    {
        await using var node = new CatalogNode(new() { Usage = _usage }, North, [North]);
        await node.Master.ReadyAsync();
        var task = node.Start(Plan);
        await node.Master.ReachAsync(task, RunPhase.Completed);
        await Assert.That(node.Master.Observer.Usage).IsEqualTo(_twoTurns);

        // The next orchestrator gets the sum with the rest of the task, also on another host.
        await Assert.That(node.Store.LoadTasks()[0].Totals.Usage).IsEqualTo(_twoTurns);
    }

    /// <summary>A later turn goes on where the time and the tokens of the earlier ones ended, also when it reports only one of them.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LaterTurnAddsToTheTotals()
    {
        const int Before = 60;
        const int Seconds = 5;
        var time = new ManualTime();
        using var log = new RunLog(Guid.NewGuid());
        var request = new RunRequest(Guid.NewGuid(), string.Empty, North, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty, Simple, string.Empty, Guid.Empty, 0);
        using var run = new RemoteRun(request, log, 0, time) { Before = new(Before, _usage) };
        run.OnProgress(new(Seconds, 0));
        await Assert.That(run.Totals.Seconds).IsEqualTo(Before + Seconds);
        run.OnUsage(_usage);
        run.OnProgress(new(Seconds + Seconds, 0));
        run.OnUsage(_usage);
        await Assert.That(run.Totals).IsEqualTo(new(Before + Seconds + Seconds, _twoTurns));
    }

    /// <summary>A master that comes later is told the project and the leader of each task, also when the host was restarted and has nothing to do.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RestartedHostNamesProjectAndLeader()
    {
        await using var grid = await TestGrid.StartAsync(North);
        var node = grid.Nodes[0];
        var project = new ProjectInfo(Guid.NewGuid(), "Sample", string.Empty, [new(node.Settings.Id, node.Folder)]);
        var request = grid.Create(Simple, _first, []) with { Project = project };
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);
        await Assert.That(FindLeader(grid.Masters[0], request.TaskId)).IsEqualTo(NorthLeads);

        await node.RestartAsync();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Observer.Listed.Length > 0);
        var task = master.Observer.Listed[0];
        await Assert.That(task.Leader).IsEqualTo(NorthLeads);
        await Assert.That(task.Project!.Id).IsEqualTo(project.Id);
        await Assert.That(task.Project.Name).IsEqualTo(project.Name);
        await Assert.That(task.Project.FindFolder(node.Settings.Id)).IsEqualTo(node.Folder);
    }

    /// <summary>A task whose orchestrators are all on other hosts fails, and the host still answers its masters.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HostWithoutAnOrchestratorRefusesTheTask()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        var request = grid.Create(Simple, _second, []);
        _ = grid.Masters[0].Link.StartTask(request);
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Failed);
        await Assert.That(grid.Masters[0].Observer.GetMessage(request.TaskId)).Contains("None of the orchestrators");

        await using var later = new TestMaster(grid.Nodes[0].Endpoint);
        await Wait.UntilAsync(() => later.Observer.Listed.Length > 0);
        await Assert.That(later.Observer.Listed[0].Phase).IsEqualTo(RunPhase.Failed);
        await Assert.That(later.Observer.Listed[0].Leader).IsEmpty();
        var other = grid.Start(Simple, _first, []);
        await grid.Masters[0].ReachAsync(other, RunPhase.Completed);
    }

    /// <summary>Cancelled budget polling cannot spin on an already cancelled timer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancellationInterruptsBudgetPolling()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var self = new NodeIdentity(Guid.NewGuid(), North, string.Empty, string.Empty, []);
        await using var hosts = new PeerHosts(self, static () => _nowhere, new(store), static (_, _, _) => { }, TimeProvider.System);
        var state = CreateState(self.Id);
        using var log = new RunLog(state.Request.TaskId);
        using var board = new SubTaskBoard(state, log, hosts, new(), new(store.FilesPath, TimeProvider.System), TimeProvider.System, static () => { });
        var work = Task.Delay(TimeSpan.FromSeconds(1));
        await Assert.That(() => board.WaitForWorkAsync(work, null, new(canceled: true))).Throws<OperationCanceledException>();
        await work;
    }

    /// <summary>A provider completing during a budget snapshot is captured before polling returns.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CompletionDuringBudgetCaptureRetainsFinalUsage()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var self = new NodeIdentity(Guid.NewGuid(), North, string.Empty, string.Empty, []);
        await using var hosts = new PeerHosts(self, static () => _nowhere, new(store), static (_, _, _) => { }, TimeProvider.System);
        var state = CreateState(self.Id);
        using var log = new RunLog(state.Request.TaskId);
        var request = new RunRequest(Guid.NewGuid(), "agent", "worker", string.Empty, string.Empty, default, string.Empty, string.Empty, string.Empty, string.Empty, state.Request.TaskId, 0);
        using var run = new RemoteRun(request, log, 0, TimeProvider.System);
        run.OnPhase(new(RunPhase.Running));
        const int input = 1000;
        const int output = 200;
        const int cached = 500;
        const int snapshots = 2;
        var usage = new RunUsage(input, output, cached);
        var saves = 0;
        using var board = new SubTaskBoard(state, log, hosts, new(), new(store.FilesPath, TimeProvider.System), TimeProvider.System, () =>
        {
            // The first snapshot has already published missing telemetry. Finish the provider
            // before the poll can decide whether to return, without relying on thread timing.
            saves++;
            if (saves == 1)
            {
                run.OnUsage(usage);
                run.OnPhase(new(RunPhase.Completed));
            }
        });
        await board.WaitForWorkAsync(run.Completion, run, CancellationToken.None);
        await Assert.That(state.Usage.Count).IsEqualTo(1);
        await Assert.That(state.Usage[0].Usage).IsEqualTo((RunUsage?)usage);
        await Assert.That(state.Usage[0].IsFinished).IsTrue();
        await Assert.That(saves).IsEqualTo(snapshots);
    }

    /// <summary>A task that is cancelled while its project is opened ends like any other.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancelledTaskEndsWhileItsProjectIsOpened()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var self = new NodeIdentity(Guid.NewGuid(), North, string.Empty, string.Empty, []);
        await using var hosts = new PeerHosts(self, static () => _nowhere, new(store), static (_, _, _) => { }, TimeProvider.System);
        var state = CreateState(self.Id);
        state.Request = state.Request with { Project = new(Guid.NewGuid(), "Sample", string.Empty, [new(self.Id, folder.Path)]) };
        using var log = new RunLog(state.Request.TaskId);
        var runner = new TaskRunner(
            state,
            log,
            hosts,
            new(),
            new(store.FilesPath, TimeProvider.System),
            TimeProvider.System,
            static () => { }) { Policies = new(store.Folder) };
        await runner.RunAsync(static () => TaskEnd.Cancelled, new(canceled: true));
        await Assert.That(state.IsFinished).IsTrue();
        await Assert.That(log.Phase).IsEqualTo(RunPhase.Cancelled);
    }

    /// <summary>A sub-task on a host that left the grid while nobody led the task goes to another node, and the old attempt ends.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SubTaskOfAMissingHostIsMoved()
    {
        await using var grid = await TestGrid.StartAsync(North);
        var request = grid.Create(Simple, _first, []);
        var worker = grid.Profile(0) with { HostId = Guid.NewGuid() };
        var state = new TaskState { Request = request, SubTasks = [new() { Id = "a", Title = "a", Prompt = FirstWord, Phase = SubTaskPhase.Running, Worker = worker, RunId = Guid.NewGuid() }] };
        grid.Nodes[0].Store.SaveTask(request.TaskId, JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState));
        await grid.Nodes[0].RestartAsync();
        await using var master = new TestMaster(grid.Nodes[0].Endpoint);
        await Wait.UntilAsync(() => master.Observer.Listed.Length > 0);
        _ = master.Link.AttachRun(request.TaskId, 0);
        await master.ReachAsync(request.TaskId, RunPhase.Completed);
        await Assert.That(master.Observer.GetPhase(request.TaskId, 1)).IsEqualTo(RunPhase.Failed);
        await Assert.That(master.Observer.GetFailure(request.TaskId, 1)).IsEqualTo(RunFailure.Unreachable);
        await Assert.That(master.Observer.GetText(request.TaskId, SecondLane)).IsEqualTo(FirstWord);
        await Assert.That(master.Observer.GetText(request.TaskId)).Contains("(by Agent of North on North)");
    }

    /// <summary>A peer other than the known leader cannot transfer its memory generation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MemoryHandoffRejectsAnUnrelatedPeer()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var time = new ManualTime();
        var self = new NodeIdentity(Guid.NewGuid(), North, string.Empty, string.Empty, []);
        await using var service = new OrchestratorService(self, static () => _nowhere, new(store), store, new(store), new(store.FilesPath, time), time);
        var origin = Guid.NewGuid();
        var previous = CreateState(origin, self.Id);
        previous.Request = previous.Request with { SharedMemory = true };
        previous.MemoryId = Guid.NewGuid();
        const string master = "master";
        service.Receive(previous, master, origin);
        var forged = CreateState(origin, self.Id);
        forged.Request = previous.Request;
        forged.MemoryId = previous.MemoryId;
        forged.MemoryGeneration = 1;
        forged.MemorySnapshot = new byte[] { 1 };
        forged.Active = 1;
        forged.Epoch = 1;

        var restarted = new NodeStore(folder.Path);
        forged.MemoryMaster = master;
        await Assert.That(restarted.MatchesStandby(forged, origin)).IsTrue();
        await Assert.That(restarted.MatchesStandby(forged, Guid.NewGuid())).IsFalse();
        forged.MemoryMaster = "other";
        await Assert.That(restarted.MatchesStandby(forged, origin)).IsFalse();
        forged.MemoryGeneration++;
        forged.MemoryMaster = master;
        await Assert.That(restarted.MatchesStandby(forged, origin)).IsFalse();
        forged.MemoryGeneration--;
        service.Receive(forged, master, Guid.NewGuid());
        await Assert.That(service.Snapshot()).IsEmpty();
    }

    /// <summary>A leader that comes back too late does not make the hosts that stand by forget what the new leader has done.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OldLeaderDoesNotReplaceTheNewState()
    {
        const int Epoch = 2;
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var time = new ManualTime();
        var self = new NodeIdentity(Guid.NewGuid(), North, string.Empty, string.Empty, []);
        await using var service = new OrchestratorService(self, static () => _nowhere, new(store), store, new(store), new(store.FilesPath, time), time);
        var (known, old) = (CreateState(Guid.NewGuid(), Guid.NewGuid(), self.Id), CreateState());
        (known.Epoch, known.Active, known.Session) = (Epoch, 1, "new");
        (old.Request, old.Epoch) = (known.Request, 1);
        service.Receive(known);
        service.Receive(old);
        time.Advance(TimeSpan.FromHours(1));
        using var stop = new CancellationTokenSource();
        var work = service.RunAsync(stop.Token);
        await Wait.UntilAsync(() => service.Snapshot().Length > 0);
        await Assert.That(service.Snapshot()[0].Epoch).IsEqualTo(Epoch + 1);
        await Assert.That(service.Snapshot()[0].Leader).IsEqualTo(NorthLeads);
        await stop.CancelAsync();
        await Assert.That(async () => await work).Throws<OperationCanceledException>();
    }

    /// <summary>A task continues after its host was restarted.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TaskSurvivesRestart()
    {
        await using var grid = await TestGrid.StartAsync(North);
        grid.Nodes[0].Driver.IsStuck = true;
        var task = grid.Start(Plan, _first, []);
        await Wait.UntilAsync(() => !grid.Nodes[0].Driver.Requests.IsEmpty);

        grid.Nodes[0].Driver.IsStuck = false;
        await grid.Nodes[0].RestartAsync();
        await using var master = new TestMaster(grid.Nodes[0].Endpoint);
        await Wait.UntilAsync(() => master.Observer.Listed.Length > 0);
        _ = master.Link.AttachRun(task, 0);

        await master.ReachAsync(task, RunPhase.Completed);
        await Assert.That(master.Observer.GetText(task)).Contains(LastResult);
    }

    /// <summary>Cancelling a task stops its nodes on every host.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancelStopsEveryNode()
    {
        await using var grid = await TestGrid.StartAsync(North, South);
        var task = grid.Start(EndlessPlan, _first, _second);
        await Wait.UntilAsync(() => grid.Masters[1].Status.Running == 1);

        grid.Masters[0].Link.CancelRun(task);

        await grid.Masters[0].ReachAsync(task, RunPhase.Cancelled);
        await Wait.UntilAsync(() => grid.Masters[1].Status.Running == 0);
        await Assert.That(grid.Nodes[0].Store.LoadTasks()[0].End.Phase).IsEqualTo(RunPhase.Cancelled);
    }

    /// <summary>Finds who leads a task as a master sees it.</summary>
    /// <param name="master">The master.</param>
    /// <param name="task">The task.</param>
    /// <returns>The agent and its host, or an empty string when the host does not list the task.</returns>
    private static string FindLeader(TestMaster master, Guid task) => Array.Find(master.Observer.Listed, run => run.RunId == task)?.Leader ?? string.Empty;

    /// <summary>Creates a task.</summary>
    /// <param name="hosts">The hosts that may lead.</param>
    /// <returns>The task.</returns>
    private static TaskState CreateState(params Guid[] hosts) => new()
    {
        Request = new(
            Guid.NewGuid(),
            Simple,
            Array.ConvertAll(hosts, static host => new NodeProfile(host, "agent", "Agent of North", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty)),
            [],
            string.Empty,
            string.Empty),
    };
}
