// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks attribution, policy enforcement and accessible budget editing.</summary>
[NotInParallel]
internal sealed class TaskBudgetTests
{
    /// <summary>The installed agent in attribution fixtures.</summary>
    private const string AgentName = "agent";

    /// <summary>The number of distinct attempts used by retry fixtures.</summary>
    private const int AttemptCount = 2;

    /// <summary>The delay before an older report is replayed.</summary>
    private const int ReplaySeconds = 2;

    /// <summary>The low token warning and pause threshold.</summary>
    private const int SmallTokenLimit = 2;

    /// <summary>The warning token threshold used by small runs.</summary>
    private const int WarningTokens = 10;

    /// <summary>The pause token threshold used by small runs.</summary>
    private const int PauseTokens = 20;

    /// <summary>The budget retained through checkpoint replay.</summary>
    private const int CheckpointLimit = 25;

    /// <summary>The upper token bound for the routing fixture.</summary>
    private const int RoutingLimit = 100;

    /// <summary>The grace period used by the deterministic clock.</summary>
    private const int GraceSeconds = 5;

    /// <summary>The editor's number of text fields.</summary>
    private const int BudgetFields = 8;

    /// <summary>The expected cost of the first explicitly priced report.</summary>
    private const decimal SmallCost = 0.000028M;

    /// <summary>The estimated cost pause threshold.</summary>
    private const decimal CostPause = 0.00005M;

    /// <summary>The budget picture width.</summary>
    private const int BudgetWidth = 560;

    /// <summary>The budget picture height.</summary>
    private const int BudgetHeight = 650;

    /// <summary>The usage picture width.</summary>
    private const int UsageWidth = 680;

    /// <summary>The usage picture height.</summary>
    private const int UsageHeight = 440;

    /// <summary>The picture content padding.</summary>
    private const int PicturePadding = 24;

    /// <summary>The first provider report.</summary>
    private static readonly RunUsage _firstReport = new(10, 4);

    /// <summary>A provider report older than the current high water mark.</summary>
    private static readonly RunUsage _olderReport = new(8, 2);

    /// <summary>The report from another physical attempt.</summary>
    private static readonly RunUsage _retryReport = new(6, 3);

    /// <summary>The sum of distinct physical attempts.</summary>
    private static readonly RunUsage _combinedReport = new(16, 7);

    /// <summary>The first explicitly priced report.</summary>
    private static readonly RunUsage _costReport = new(6, 4);

    /// <summary>The larger explicitly priced report.</summary>
    private static readonly RunUsage _largerReport = new(12, 8);

    /// <summary>The cumulative report retained in checkpoints.</summary>
    private static readonly RunUsage _checkpointReport = new(12, 3);

    /// <summary>The per-attempt report used by routed tests.</summary>
    private static readonly RunUsage _routingReport = new(10, 5);

    /// <summary>The report after a routed retry.</summary>
    private static readonly RunUsage _routingTotal = new(20, 10);

    /// <summary>The token counts shown in usage pictures.</summary>
    private static readonly RunUsage _picturedReport = new(12_000, 3000);

    /// <summary>The explicitly known prices used by the fixtures.</summary>
    private static readonly TaskBudget _prices = new() { InputPricePerMillion = 2, OutputPricePerMillion = 4, Currency = "USD" };

    /// <summary>The policy shown in budget editor pictures.</summary>
    private static readonly TaskBudget _picturedPolicy = new()
    {
        WarnTokens = 5000,
        PauseTokens = 10_000,
        InputPricePerMillion = 2,
        OutputPricePerMillion = 4,
        Currency = "USD",
        WarnCost = 1,
        PauseCost = 2,
    };

    /// <summary>A small changed report within the telemetry grace.</summary>
    private static readonly RunUsage _smallReport = new(2, 1);

    /// <summary>The delay allowing the Master to disconnect before scheduled work starts.</summary>
    private static readonly TimeSpan _scheduleDelay = TimeSpan.FromSeconds(2);

    /// <summary>A deterministic report time.</summary>
    private static readonly DateTimeOffset _now = DateTimeOffset.UnixEpoch;

    /// <summary>Allows a reviewed control message to reach the active host.</summary>
    private static readonly TimeSpan _settle = TimeSpan.FromMilliseconds(300);

    /// <summary>Replays and older reports cannot double count a run, but real retries retain consumed usage.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RetriesAndHostAttributionRemainDistinct()
    {
        var first = Node(Guid.NewGuid(), "first");
        var second = Node(Guid.NewGuid(), "second");
        var id = Guid.NewGuid();
        var entries = new List<TaskUsageEntry>();
        _ = TaskUsage.Record(entries, id, first, _now, _firstReport);
        _ = TaskUsage.Record(entries, id, first, _now.AddSeconds(1), _firstReport);
        _ = TaskUsage.Record(entries, id, first, _now.AddSeconds(ReplaySeconds), _olderReport, finished: true);
        _ = TaskUsage.Record(entries, Guid.NewGuid(), second, _now, _retryReport, finished: true);
        await Assert.That(entries.Count).IsEqualTo(AttemptCount);
        await Assert.That(TaskUsage.Reported(entries)).IsEqualTo(_combinedReport);
        await Assert.That(TaskUsage.Reported(entries, first.HostId)).IsEqualTo(_firstReport);
        await Assert.That(TaskUsage.Reported(entries, agent: "second")).IsEqualTo(_retryReport);
        await Assert.That(entries[0].Reported).IsEqualTo(_now);
    }

    /// <summary>An absent report is different from a provider explicitly reporting zero.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingReportsAndExplicitZeroStayDistinct()
    {
        var entries = new List<TaskUsageEntry>();
        var node = Node(Guid.NewGuid(), AgentName);
        var id = Guid.NewGuid();
        _ = TaskUsage.Record(entries, id, node, _now);
        await Assert.That(TaskUsage.Reported(entries)).IsNull();
        await Assert.That(TaskUsage.Describe(entries, null)).Contains("Unavailable reports 1 of 1");
        _ = TaskUsage.Record(entries, id, node, _now, new(0, 0));
        await Assert.That(TaskUsage.Reported(entries)).IsEqualTo(new RunUsage(0, 0));
        await Assert.That(TaskUsage.Estimate(TaskUsage.Reported(entries), new())).IsNull();
    }

    /// <summary>Costs use supplied prices, warnings precede a pause, and unavailable data never becomes a price.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExplicitCostAndTokenThresholdsAreEvaluated()
    {
        var entries = new List<TaskUsageEntry>();
        var node = Node(Guid.NewGuid(), AgentName);
        var id = Guid.NewGuid();
        var budget = _prices with { WarnTokens = WarningTokens, PauseTokens = PauseTokens };
        _ = TaskUsage.Record(entries, id, node, _now, _costReport);
        var first = TaskUsage.Evaluate(entries, budget, _now);
        await Assert.That(first.Pause).IsEmpty();
        await Assert.That(first.Warning).Contains("warning threshold");
        await Assert.That(TaskUsage.Estimate(_costReport, budget)).IsEqualTo(SmallCost);
        _ = TaskUsage.Record(entries, id, node, _now, _largerReport);
        await Assert.That(TaskUsage.Evaluate(entries, budget, _now).Pause).Contains("pause threshold");
        await Assert.That(TaskUsage.Evaluate(entries, budget with { PauseTokens = 0, PauseCost = CostPause }, _now).Pause).Contains("pause threshold");
        await Assert.That(TaskUsage.Evaluate(entries, new() { PauseCost = 1 }, _now).Pause).Contains("invalid");
    }

    /// <summary>Missing and stale reports pause after the configured grace, including failed attempts with no report.</summary>
    /// <param name="finished">Whether the unavailable attempt has ended.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task TelemetryGraceIsConservative(bool finished)
    {
        var entries = new List<TaskUsageEntry>();
        var node = Node(Guid.NewGuid(), AgentName);
        var id = Guid.NewGuid();
        var budget = new TaskBudget { PauseTokens = WarningTokens, TelemetryTimeoutSeconds = GraceSeconds };
        _ = TaskUsage.Record(entries, id, node, _now, finished: finished);
        await Assert.That(TaskUsage.Evaluate(entries, budget, _now.AddSeconds(GraceSeconds - 1)).Pause).IsEmpty();
        await Assert.That(TaskUsage.Evaluate(entries, budget, _now.AddSeconds(GraceSeconds)).Pause).Contains("missing or delayed");
        await Assert.That(TaskUsage.Evaluate(entries, budget with { TelemetryTimeoutSeconds = 0 }, _now.AddDays(1)).Pause).IsEmpty();
        _ = TaskUsage.Record(entries, id, node, _now.AddSeconds(GraceSeconds), _smallReport, finished);
        await Assert.That(TaskUsage.Evaluate(entries, budget, _now.AddSeconds(GraceSeconds)).Pause).IsEmpty();
        await Assert.That(TaskUsage.Evaluate(entries, budget, _now.AddSeconds(GraceSeconds + GraceSeconds)).Pause.Length > 0).IsEqualTo(!finished);
    }

    /// <summary>Checkpoint replay and compatible task JSON retain policy and the ledger without duplicated totals.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task JsonRoundTripRetainsLedgerAndBudget()
    {
        var node = Node(Guid.NewGuid(), AgentName);
        var state = new TaskState { Request = new(Guid.NewGuid(), "goal", [node], [], string.Empty, string.Empty) { Budget = new() { PauseTokens = CheckpointLimit }, IsGoal = true } };
        var run = Guid.NewGuid();
        _ = TaskUsage.Record(state.Usage, run, node, _now, _checkpointReport);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState);
        var restored = JsonSerializer.Deserialize(bytes, EngineJsonContext.Default.TaskState)!;
        _ = TaskUsage.Record(restored.Usage, run, node, _now, _checkpointReport);
        await Assert.That(restored.Request.Budget!.PauseTokens).IsEqualTo(CheckpointLimit);
        await Assert.That(TaskUsage.Reported(restored.Usage)).IsEqualTo(_checkpointReport);
        var request = JsonSerializer.SerializeToUtf8Bytes(state.Request, ControlJsonContext.Default.TaskRequest);
        await Assert.That(JsonSerializer.Deserialize(request, ControlJsonContext.Default.TaskRequest)!.Budget).IsEqualTo(state.Request.Budget);
    }

    /// <summary>Large counters saturate and malformed telemetry cannot turn consumption negative.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InvalidReportsCannotReduceOrOverflowTotals()
    {
        var entries = new List<TaskUsageEntry>();
        var node = Node(Guid.NewGuid(), AgentName);
        var id = Guid.NewGuid();
        _ = TaskUsage.Record(entries, id, node, _now, new(long.MaxValue, long.MaxValue));
        _ = TaskUsage.Record(entries, Guid.NewGuid(), node, _now, new(1, 1));
        _ = TaskUsage.Record(entries, id, node, _now, new(-1, -1));
        await Assert.That(TaskUsage.Reported(entries)).IsEqualTo(new RunUsage(long.MaxValue, long.MaxValue));
        await Assert.That(() => TaskUsage.Record(entries, id, Node(Guid.NewGuid(), "other"), _now)).Throws<InvalidDataException>();
    }

    /// <summary>A host enforces scheduled goal budgets with the Master disconnected and retains its hold through restart.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ScheduledBudgetPausesWithoutMasterAndRecovers()
    {
        await using var grid = await TestGrid.StartAsync("Budget host");
        var (master, node) = (grid.Masters[0], grid.Nodes[0]);
        node.Driver.IsStuck = true;
        var due = new ScheduledTask(Guid.NewGuid(), "scheduled goal", ScheduleRepeat.Once, TimeProvider.System.GetLocalNow().DateTime)
        {
            IsGoal = true,
            Next = TimeProvider.System.GetUtcNow() + _scheduleDelay,
            Budget = new() { PauseTokens = WarningTokens, TelemetryTimeoutSeconds = 1 },
        };
        var agenda = new Agenda([due], [grid.Profile(0)], [], [], Guid.NewGuid(), TimeZoneInfo.Utc.ToSerializedString());
        await Assert.That(master.Link.SetAgenda(agenda)).IsTrue();
        await Wait.UntilAsync(() => node.Store.LoadAgendas().Count == 1);
        await master.DisposeAsync();
        _ = grid.Masters.Remove(master);
        await Wait.UntilAsync(() => node.Store.LoadTasks().Exists(static task => task.IsPaused));
        var saved = node.Store.LoadTasks()[0];
        await Assert.That(saved.Request.Budget).IsEqualTo(due.Budget);
        await Assert.That(saved.BudgetPause).Contains("missing or delayed");
        await node.RestartAsync();
        await using var next = new TestMaster(node.Endpoint);
        await next.ReadyAsync();
        _ = next.Link.AttachRun(saved.Request.TaskId, 0);
        await next.ReachAsync(saved.Request.TaskId, RunPhase.Paused);
        var attempts = node.Driver.Requests.Count;
        next.Link.SetPaused(saved.Request.TaskId, false);
        await Task.Delay(_settle);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(attempts);
        await next.ReachAsync(saved.Request.TaskId, RunPhase.Paused);
        node.Driver.Answers.Enqueue(GoalReport.Reached);
        node.Driver.IsStuck = false;
        await Assert.That(next.Link.SetTaskBudget(new(saved.Request.TaskId, null))).IsTrue();
        await next.ReachAsync(saved.Request.TaskId, RunPhase.Completed);
        await Assert.That(node.Store.LoadTasks()[0].Request.Budget).IsNull();
    }

    /// <summary>Real routed success and failure reports are persisted for each distinct attempt.</summary>
    /// <param name="failure">Whether the provider fails and is retried.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task RoutedUsageSurvivesSuccessAndFailure(bool failure)
    {
        await using var grid = await TestGrid.StartAsync("Usage host");
        var node = grid.Nodes[0];
        node.Driver.UsageReport = _routingReport;
        node.Driver.Failure = failure ? RunFailure.Agent : RunFailure.None;
        var request = grid.Create("work", [0], []) with { Budget = new() { WarnTokens = WarningTokens, PauseTokens = RoutingLimit } };
        await Assert.That(grid.Masters[0].Link.StartTask(request)).IsTrue();
        await grid.Masters[0].ReachAsync(request.TaskId, failure ? RunPhase.Failed : RunPhase.Completed);
        var saved = node.Store.LoadTasks()[0];
        await Assert.That(saved.Usage.Count).IsEqualTo(failure ? AttemptCount : 1);
        await Assert.That(TaskUsage.Reported(saved.Usage)).IsEqualTo(failure ? _routingTotal : _routingReport);
        await Assert.That(saved.BudgetWarned).IsTrue();
    }

    /// <summary>Distributed worker usage joins the leader totals under the same task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WorkerReportsJoinTaskTotals()
    {
        const int ExpectedAttempts = 3;
        await using var grid = await TestGrid.StartAsync("Leader", "Worker");
        foreach (var node in grid.Nodes)
        {
            node.Driver.UsageReport = new(1, 1);
        }

        const string Prompt = FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"alpha"}]}""";
        var request = grid.Create(Prompt, [0], [1]) with { Budget = new() { WarnTokens = SmallTokenLimit } };
        await Assert.That(grid.Masters[0].Link.StartTask(request)).IsTrue();
        await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);
        var saved = grid.Nodes[0].Store.LoadTasks()[0];
        await Assert.That(saved.Usage.Count).IsEqualTo(ExpectedAttempts);
        await Assert.That(TaskUsage.Reported(saved.Usage)).IsEqualTo(new RunUsage(ExpectedAttempts, ExpectedAttempts));
        await Assert.That(TaskUsage.Reported(saved.Usage, grid.Nodes[1].Settings.Id)).IsEqualTo(new RunUsage(1, 1));
    }

    /// <summary>Editing a schedule retains and updates its per-occurrence policy.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ScheduleEditorKeepsBudget() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var owner = new FakeScheduleOwner();
        var editor = new ScheduleViewModel(owner, main.Projects, [], new ManualTime());
        editor.Add();
        editor.Prompt = "scheduled goal";
        editor.IsGoal = true;
        var budget = new TaskBudget { WarnTokens = 1, PauseTokens = SmallTokenLimit };
        editor.Budget.Show(budget);
        editor.Save();
        await Assert.That(owner.Saved[0].Budget).IsEqualTo(budget);
        editor.Change(editor.Items[0]);
        await Assert.That(editor.Budget.Read()).IsEqualTo(budget);
        editor.Budget.PauseTokens = "20";
        editor.Save();
        await Assert.That(owner.Saved[0].Budget!.PauseTokens).IsEqualTo(PauseTokens);
    });

    /// <summary>The editor validates explicit prices and retains a policy while a schedule is edited.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EditorRejectsInvalidPrices()
    {
        var editor = new TaskBudgetViewModel { IsEnabled = true, PauseCost = "5" };
        await Assert.That(() => editor.Read()).Throws<InvalidOperationException>();
        editor.InputPrice = "2";
        editor.OutputPrice = "4";
        editor.Currency = "USD";
        var policy = editor.Read();
        editor.Show(policy);
        await Assert.That(editor.Read()).IsEqualTo(policy);
        editor.PauseTokens = "-1";
        await Assert.That(() => editor.Read()).Throws<InvalidOperationException>();
    }

    /// <summary>All editable controls expose names and remain keyboard reachable in both themes.</summary>
    /// <param name="theme">The selected theme.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task BudgetEditorIsAccessible(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var themes = new ThemeService(Application.Current!, theme);
        var editor = new TaskBudgetViewModel();
        editor.Show(_picturedPolicy);
        var view = new TaskBudgetView { DataContext = editor };
        var window = new Window { Width = BudgetWidth, Height = BudgetHeight, Content = new Border { Padding = new(PicturePadding), Child = view } };
        window.Show();
        var fields = new List<TextBox>();
        foreach (var child in view.GetVisualDescendants())
        {
            if (child is not TextBox field)
            {
                continue;
            }

            fields.Add(field);
        }

        await Assert.That(fields.Count).IsEqualTo(BudgetFields);
        foreach (var field in fields)
        {
            await Assert.That(AutomationProperties.GetName(field)).IsNotEmpty();
        }

        _ = fields[0].Focus();
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        await Assert.That(fields[1].IsKeyboardFocusWithin).IsTrue();
        await Pictures.SaveAsync(window, $"issue-16-budget-{theme}");
        window.Close();
    });

    /// <summary>The usage view displays host attribution, available reports and explicit estimates in both themes.</summary>
    /// <param name="theme">The selected theme.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task UsageViewDistinguishesReportsFromEstimates(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var themes = new ThemeService(Application.Current!, theme);
        var entries = new List<TaskUsageEntry>();
        var node = Node(Guid.NewGuid(), "Research agent");
        _ = TaskUsage.Record(entries, Guid.NewGuid(), node, _now, _picturedReport, finished: true);
        _ = TaskUsage.Record(entries, Guid.NewGuid(), node, _now);
        var summary = TaskUsage.Describe(entries, _prices, static _ => "Studio PC");
        var lane = new LaneViewModel(new(Guid.NewGuid(), 0), new("Orchestrator", "Research agent", "Studio PC", string.Empty, string.Empty));
        lane.Apply(new(node.HostId, FeedKind.Activity, lane.Key, 0, null, new RunActivity(RunActivity.TaskUsage, summary)));
        var view = new TaskUsageView { DataContext = lane };
        view.FindControl<Expander>("Details")!.IsExpanded = true;
        var window = new Window { Width = UsageWidth, Height = UsageHeight, Content = new Border { Padding = new(PicturePadding), Child = view } };
        window.Show();
        await Assert.That(lane.TaskUsageSummary).Contains("Unavailable reports 1 of 2");
        await Assert.That(lane.TaskUsageSummary).Contains("Estimated cost 0.036 USD");
        await Assert.That(lane.TaskUsageSummary).Contains("Research agent on Studio PC");
        await Assert.That(AutomationProperties.GetName(view.FindControl<TextBlock>("Summary")!)).Contains("Reported input");
        await Pictures.SaveAsync(window, $"issue-16-usage-{theme}");
        window.Close();
    });

    /// <summary>Creates an attributed agent.</summary>
    /// <param name="host">The executing host.</param>
    /// <param name="id">The installed agent.</param>
    /// <returns>The profile.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static NodeProfile Node(Guid host, string id) => new(host, id, id, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
}
