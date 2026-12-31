// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks independent experiments and conservative Git cleanup.</summary>
[NotInParallel]
internal sealed class ConversationBranchTests
{
    /// <summary>The first source request.</summary>
    private const string First = "first approach";

    /// <summary>The experimental request.</summary>
    private const string Experiment = "another approach";

    /// <summary>The experimental folder name.</summary>
    private const string ExperimentFolder = "experiment";

    /// <summary>A source change made during the integration test.</summary>
    private const string SourceWork = "source work";

    /// <summary>A source change that must never reach an experimental HEAD checkout.</summary>
    private const string SourceEdit = "source edit";

    /// <summary>The Git reference lookup command.</summary>
    private const string ResolveReference = "rev-parse";

    /// <summary>The wire size of one source identifier.</summary>
    private const int GuidBytes = 16;

    /// <summary>The number of retained source turns.</summary>
    private const int TwoTurns = 2;

    /// <summary>The screenshot window width.</summary>
    private const int PictureWidth = 760;

    /// <summary>The screenshot window height.</summary>
    private const int PictureHeight = 520;

    /// <summary>The destination receives only the reviewed history, with recognized credentials removed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HandoffPreviewIsBoundedAndFrozen()
    {
        var host = Guid.NewGuid();
        const string later = "After preview";
        var run = Summary("password=example-value");
        var source = new ThreadViewModel(run, host, static (_, _) => { }, new NoQueues());
        source.Branching.Open();
        await Assert.That(source.Branching.Preview).Contains("Sensitive message omitted").And.DoesNotContain("example-value");
        source.Apply(new(host, FeedKind.Answer, new(run.RunId, 0), 0, new(later), null));
        await Assert.That(source.Branching.Preview).DoesNotContain(later);
        source.Branching.Open();
        await Assert.That(source.Branching.Preview).Contains(later);
    }

    /// <summary>Public messages survive restart while streamed credentials and tools stay private.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LeaderHandoffAfterRestart()
    {
        var host = Guid.NewGuid();
        var run = Summary(First);
        var source = new ThreadViewModel(run, host, static (_, _) => { }, new NoQueues());
        var lane = new LaneKey(run.RunId, 0);
        source.Apply(new(host, FeedKind.Answer, lane, 0, new("password=\n\n"), null));
        source.Apply(new(host, FeedKind.Answer, lane, 0, new("hidden-value"), null));
        source.Apply(new(host, FeedKind.Activity, lane, 0, null, new RunActivity(RunActivity.UserMessage, "Please steer")));
        source.Apply(new(host, FeedKind.Activity, lane, 0, null, new RunActivity("Read", "private-tool")));
        source.Begin(Summary("second request"), host);
        source.Begin(Summary("third request"), host);
        var restored = ThreadViewModel.Restore(source.Capture(), static (_, _) => { }, new NoQueues())!;
        var history = restored.CreateHistory();
        await Assert.That(history).Contains(First).And.Contains("Please steer").And.Contains("second request").And.Contains("third request");
        await Assert.That(history).DoesNotContain("hidden-value").And.DoesNotContain("private-tool");
    }

    /// <summary>The notice fits the same budget and a truncated pair never starts with half an emoji.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HandoffBudgetIncludesNotice()
    {
        const int limit = 40_000;
        const string marker = "Earlier context omitted\n";
        var history = ConversationContext.LimitHistory($"{new string('a', limit)}😀{new string('b', limit - marker.Length - 1)}");
        await Assert.That(history.Length).IsEqualTo(limit - 1);
        await Assert.That(history).StartsWith(marker).And.EndsWith("b");
        await Assert.That(char.IsLowSurrogate(history[marker.Length])).IsFalse();
    }

    /// <summary>Explicit files and summaries share the history budget and remain immutable after review.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReviewedReferenceSurvivesFailedReplacement()
    {
        using var folder = new TestFolder();
        const string reference = "Original reference";
        var path = Path.Combine(folder.Path, "review.md");
        var source = new ThreadViewModel(Summary(new('a', ConversationContext.MaxHistory)), Guid.NewGuid(), static (_, _) => { }, new NoQueues());
        var form = source.Branching;
        form.Open();
        form.Summary = "Earlier decision";
        await File.WriteAllTextAsync(path, reference);
        form.AttachReference(path);
        await Assert.That(form.Preview.Length).IsLessThanOrEqualTo(ConversationContext.MaxHistory);
        await Assert.That(form.Preview).Contains("Earlier decision").And.Contains("Earlier context omitted").And.Contains(reference);
        await Assert.That(form.Preview).DoesNotContain(folder.Path);
        await File.WriteAllTextAsync(path, "token=do-not-share");
        form.AttachReference(path);
        await Assert.That(form.Message).Contains("credential");
        await Assert.That(form.Preview).Contains(reference).And.DoesNotContain("do-not-share");
        form.RemoveReference();
        await Assert.That(form.Preview).DoesNotContain(reference);
        form.Summary = "password=must-not-send";
        form.Prompt = Experiment;
        await form.StartAsync();
        await Assert.That(form.Message).Contains("credentials");
        await Assert.That(form.Preview).DoesNotContain("must-not-send");
    }

    /// <summary>The source boundary excludes later turns and keeps visible formatted output.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SelectedTurnBoundsContext()
    {
        var host = Guid.NewGuid();
        var first = Summary(First);
        var source = new ThreadViewModel(first, host, static (_, _) => { }, new NoQueues());
        source.Apply(new(host, FeedKind.Answer, new(first.RunId, 0), 0, new("# Answer\n```cs\nreturn 1;\n```\n"), null));
        source.Apply(new(host, FeedKind.Reasoning, new(first.RunId, 0), 0, new("hidden reasoning"), null));
        source.Begin(Summary("later request"), host);
        source.Apply(new(host, FeedKind.Answer, new(source.TaskId, 0), 0, new("later answer"), null));
        var history = source.CreateBranchHistory(first.RunId);
        await Assert.That(history).Contains(First).And.Contains("return 1;").And.Contains("Answer");
        await Assert.That(history).DoesNotContain("later").And.DoesNotContain("hidden reasoning");
        await Assert.That(source.ListBranchTurns().Length).IsEqualTo(TwoTurns);
        await Assert.That(() => source.CreateBranchHistory(Guid.NewGuid())).Throws<InvalidOperationException>();
    }

    /// <summary>Source links persist without adopting the source's queues or approvals.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SourceLinkSurvivesSettingsAndWire()
    {
        using var folder = new TestFolder();
        var host = Guid.NewGuid();
        var origin = new ConversationBranch(Guid.NewGuid(), First, host, "source", ExperimentFolder, "branch") { History = "inherited context\n" };
        var summary = Summary(Experiment) with { BranchSourceId = origin.TaskId };
        var branch = new ThreadViewModel(summary, host, static (_, _) => { }, new NoQueues()) { Origin = origin };
        var store = new MasterStore(folder.Path);
        store.Save(new() { Conversations = [branch.Capture()] });
        var restored = ThreadViewModel.Restore(store.Load().Conversations[0], static (_, _) => { }, new NoQueues())!;
        await Assert.That(restored.Origin).IsEqualTo(origin);
        await Assert.That(restored.CreateBranchHistory(restored.TaskId)).Contains("inherited context").And.Contains(Experiment);
        await Assert.That(restored.CreateHistory()).Contains("inherited context");
        await Assert.That(restored.Queue.HasItems).IsFalse();
        await Assert.That(restored.Approvals).IsEmpty();
        using var buffer = new FrameBuffer();
        WireCodec.WriteRuns(buffer, [summary]);
        var data = buffer.Written.ToArray();
        await Assert.That(WireCodec.ReadRuns(data)[0].BranchSourceId).IsEqualTo(origin.TaskId);
        await Assert.That(WireCodec.ReadRuns(data.AsSpan(0, data.Length - GuidBytes))[0].BranchSourceId).IsEqualTo(Guid.Empty);
    }

    /// <summary>A prior provider cannot donate its session to a later run or erase that run's binding on replay.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task PriorSessionCannotFollowAnotherTurn()
    {
        var host = Guid.NewGuid();
        var run = Summary(First);
        var thread = new ThreadViewModel(run, host, static (_, _) => { }, new NoQueues());
        var prior = new LaneKey(run.RunId, 0);
        thread.Apply(new(host, FeedKind.Session, prior, 0, null, "old-native-session"));
        thread.Begin(Summary(Experiment), host);
        thread.Apply(new(host, FeedKind.Session, prior, 0, null, "delayed-session"));
        await Assert.That(thread.Session).IsEmpty();
        var restored = ThreadViewModel.Restore(thread.Capture(), static (_, _) => { }, new NoQueues())!;
        await Assert.That(restored.Session).IsEmpty();
        const string current = "current-native-session";
        restored.Apply(new(host, FeedKind.Session, new(thread.TaskId, 0), 0, null, current));
        restored.Apply(new(host, FeedKind.Activity, prior, 0, null, new RunActivity("New orchestrator", "former leader")));
        await Assert.That(restored.Session).IsEqualTo(current);
        await Assert.That(restored.CreateHistory()).DoesNotContain(current);
    }

    /// <summary>Exercises review and approval across a live Master and node connection.</summary>
    /// <returns>The serialized worktree and drift assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CompareThroughMaster() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(new(folder.Path), node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Orchestrators[0].IsReady);
        var link = main.Hosts[0].Link;
        var prepare = new ProjectCommand(ProjectAction.PrepareComparison, repository.Root);
        var source = await HostCalls.RunProjectAsync(link, prepare, CancellationToken.None);
        await Assert.That(source.Problem).IsEmpty();
        await Assert.That(source.ComparisonBase).IsNotEmpty();
        var create = CreateWorktree(repository) with { Action = ProjectAction.CreateCandidate, ComparisonBase = source.ComparisonBase };
        var result = await HostCalls.RunProjectAsync(link, create, CancellationToken.None);
        await Assert.That(result.Problem).IsEmpty();
        await Assert.That(result.Text).IsEqualTo(create.Name);
        var path = Path.Combine(result.Folder, TestRepository.FileName);
        await File.WriteAllTextAsync(path, Experiment);
        var review = create with { Action = ProjectAction.PreviewCandidate };
        var preview = await HostCalls.RunProjectAsync(link, review, CancellationToken.None);
        await Assert.That(preview.Text).Contains(Experiment);
        await Assert.That(preview.CandidateTree).IsNotEmpty();
        var apply = create with { Action = ProjectAction.ApplyCandidate, CandidateTree = preview.CandidateTree };
        await File.WriteAllTextAsync(path, SourceWork);
        var stale = await HostCalls.RunProjectAsync(link, apply, CancellationToken.None);
        await Assert.That(stale.Problem).Contains("candidate changed");
        await Assert.That(await repository.GitAsync("status", "--porcelain")).IsEmpty();
        var revised = await HostCalls.RunProjectAsync(link, review, CancellationToken.None);
        await Assert.That(revised.Text).Contains(SourceWork);
        var accepted = await HostCalls.RunProjectAsync(link, apply with { CandidateTree = revised.CandidateTree }, CancellationToken.None);
        await Assert.That(accepted.Problem).IsEmpty();
        await Assert.That(accepted.CandidateTree).IsEqualTo(revised.CandidateTree);
        await Assert.That(repository.Read(TestRepository.FileName)).IsEqualTo(SourceWork);
    });

    /// <summary>A native follow-up stays in the conversation and cannot race a newer request.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NativeFollowUpPreservesThread() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var main = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.Prompt = First;
        await main.SendAsync();
        var source = main.Selected!;
        await Wait.UntilAsync(() => !source.IsActive);
        var session = source.Session;
        await Assert.That(session).IsNotEmpty();
        var form = source.Branching;
        form.Open(handoff: true);
        form.Destination = form.Destinations[0];
        await Assert.That(form.UsesNative).IsTrue();
        await Assert.That(form.SharedMemory).IsTrue();
        await Assert.That(form.AllowCloudMemory).IsFalse();
        form.AllowCloudMemory = true;
        await Assert.That(form.UsesNative).IsFalse();
        form.SharedMemory = false;
        await Assert.That(form.AllowCloudMemory).IsFalse();
        await Assert.That(form.UsesNative).IsFalse();
        form.SharedMemory = true;
        await Assert.That(form.UsesNative).IsTrue();
        form.Prompt = Experiment;
        await form.StartAsync();
        await Assert.That(form.Message).IsEmpty();
        await Assert.That(main.Selected).IsEqualTo(source);
        await Wait.UntilAsync(() => !source.IsActive);
        await Assert.That(source.TaskIds.Count).IsEqualTo(TwoTurns);
        await Assert.That(node.Driver.Requests.ToArray()[^1].SessionId).IsEqualTo(session);
        await Assert.That(store.Load().Conversations[0].Leader).IsEqualTo(source.Leader);
        form.Open(handoff: true);
        form.Destination = form.Destinations[0];
        form.Prompt = "unsent";
        main.Composer.Prompt = "newer turn";
        await main.SendAsync();
        await Wait.UntilAsync(() => !source.IsActive);
        await form.StartAsync();
        await Assert.That(form.Message).Contains("source changed");
        await Assert.That(form.Prompt).IsEqualTo("unsent");
    });

    /// <summary>A new Master instance resumes the retained session on the original installation.</summary>
    /// <returns>The restart and follow-up assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReconnectResumesOriginalProvider() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        Guid id;
        string session;
        await using (var original = CreateMain(store, node, themes))
        {
            await Wait.UntilAsync(() => original.Orchestrators.Count == 1 && original.Orchestrators[0].IsReady);
            original.Composer.Prompt = First;
            await original.SendAsync();
            var thread = original.Selected!;
            await Wait.UntilAsync(() => !thread.IsActive);
            id = thread.TaskId;
            session = thread.Session;
        }

        await Assert.That(session).IsNotEmpty();
        await using var restored = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => restored.Orchestrators.Count == 1 && restored.Orchestrators[0].IsReady);
        var retained = Array.Find([.. restored.Threads], item => item.TaskId == id)!;
        restored.Open(retained);
        var form = retained.Branching;
        form.Open(handoff: true);
        form.Destination = form.Destinations[0];
        await Assert.That(form.UsesNative).IsTrue();
        form.Prompt = Experiment;
        await form.StartAsync();
        await Assert.That(form.Message).IsEmpty();
        await Wait.UntilAsync(() => !retained.IsActive);
        await Assert.That(retained.TaskIds.Count).IsEqualTo(TwoTurns);
        await Assert.That(node.Driver.Requests.ToArray()[^1].SessionId).IsEqualTo(session);
    });

    /// <summary>The provider switch is reachable by keyboard and displays a portable preview after compaction and restart.</summary>
    /// <returns>The rendered view and transfer assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SwitchProviderAfterCompaction() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var host = Guid.NewGuid();
        var source = new ThreadViewModel(Summary(new('a', ConversationContext.MaxHistory)), host, static (_, _) => { }, new NoQueues());
        source.Begin(Summary("Retain the reviewed decision"), host);
        var restored = ThreadViewModel.Restore(source.Capture(), static (_, _) => { }, new NoQueues())!;
        var agent = new NodeViewModel(host, new("other", AgentKind.Codex, "Codex", "1", string.Empty, [], default), null, static () => { }) { HostName = "Test computer" };
        var form = restored.Branching;
        form.ListDestinations = () => [agent];
        var view = new BranchView { DataContext = form };
        var window = new Window { Content = view, Width = PictureWidth, Height = PictureHeight };
        window.Show();
        var open = view.FindControl<Button>("SwitchProvider")!;
        _ = open.Focus();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        var destination = view.FindControl<ComboBox>("HandoffAgent")!;
        await Assert.That(window.FocusManager!.GetFocusedElement()).IsEqualTo(destination);
        destination.SelectedIndex = 0;
        window.UpdateLayout();
        await Assert.That(form.Destination).IsEqualTo(agent);
        await Assert.That(form.UsesNative).IsFalse();
        await Assert.That(form.Preview).Contains("Earlier context omitted").And.Contains("Retain the reviewed decision");
        await Assert.That(view.FindControl<Button>("ContinueProvider")!.IsVisible).IsTrue();
        await Assert.That(view.FindControl<Button>("StartBranch")!.IsVisible).IsFalse();
        await Pictures.SaveAsync(window, "switch-provider");
        window.Close();
    });

    /// <summary>Each independent branch has its own memory choice and never inherits cloud consent.</summary>
    /// <param name="local">Whether the branch keeps local memory.</param>
    /// <param name="cloud">Whether the user opts in to cloud recall for this branch.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true, false)]
    [Arguments(true, true)]
    [Arguments(false, false)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SavesBranchMemoryChoices(bool local, bool cloud) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var main = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.AllowCloudMemory = true;
        main.Composer.Prompt = First;
        await main.SendAsync();
        var source = main.Selected!;
        await Wait.UntilAsync(() => !source.IsActive);
        var original = node.Store.ReadCheckpoint(source.TaskId);
        await Assert.That(original.Request.AllowCloudMemory).IsTrue();
        var form = source.Branching;
        form.Open();
        await Assert.That(form.SharedMemory).IsTrue();
        await Assert.That(form.AllowCloudMemory).IsFalse();
        form.SharedMemory = local;
        form.AllowCloudMemory = cloud;
        form.Prompt = Experiment;
        await form.StartAsync();
        var branch = main.Selected!;
        await Assert.That(branch).IsNotEqualTo(source);
        await Wait.UntilAsync(() => !branch.IsActive);
        var checkpoint = node.Store.ReadCheckpoint(branch.TaskId);
        await Assert.That(checkpoint.Request.SharedMemory).IsEqualTo(local);
        await Assert.That(checkpoint.Request.AllowCloudMemory).IsEqualTo(cloud);
        await Assert.That(checkpoint.MemoryId).IsNotEqualTo(original.MemoryId);
        var saved = Array.Find(store.Load().Conversations, static item => item.Branch is not null)!;
        await Assert.That(saved.SharedMemory).IsEqualTo(local);
        await Assert.That(saved.AllowCloudMemory).IsEqualTo(cloud);
    });

    /// <summary>A real master creates a separate task and provider session while source approvals and queues stay put.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StartsIndependently() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var main = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.Prompt = First;
        await main.SendAsync();
        var source = main.Selected!;
        await Wait.UntilAsync(() => !source.IsActive);
        var firstId = source.TaskId;
        main.Composer.Prompt = $"{FakeDriver.PlanMark}{{\"tasks\":[{{\"id\":\"approval\",\"title\":\"Approve a file\",\"prompt\":\"{FakeDriver.AskPrompt}\"}}]}}\n.";
        await main.SendAsync();
        await Wait.UntilAsync(() => source.Approvals.Count > 0);
        main.Composer.Prompt = "source queued";
        await main.QueueAsync();
        main.Composer.Prompt = "unsent draft";
        source.Branching.Open();
        source.Branching.Turn = source.Branching.Turns[0];
        source.Branching.Prompt = Experiment;
        var chosen = source.Branching.Destinations[0];
        var originalModel = chosen.Model;
        source.Branching.Destination = chosen;
        source.Branching.SelectedModel = new("unavailable-model", "Unavailable", string.Empty);
        await source.Branching.StartAsync();
        await Assert.That(source.Branching.Message).Contains("unavailable");
        await Assert.That(main.Selected).IsEqualTo(source);
        await Assert.That(chosen.Model).IsEqualTo(originalModel);
        source.Branching.SelectedModel = originalModel;
        await source.Branching.StartAsync();
        var branch = main.Selected!;
        await Assert.That(branch).IsNotEqualTo(source);
        await Wait.UntilAsync(() => !branch.IsActive);
        await Assert.That(branch.TaskIds.Count).IsEqualTo(1);
        await Assert.That(source.Approvals.Count).IsEqualTo(1);
        await Assert.That(source.Queue.HasItems).IsTrue();
        await Assert.That(branch.Approvals).IsEmpty();
        await Assert.That(branch.Queue.HasItems).IsFalse();
        await Assert.That(branch.Origin!.TaskId).IsEqualTo(firstId);
        await Assert.That(main.Composer.Prompt).IsEqualTo("unsent draft");
        var received = node.Driver.Requests.ToArray()[^1];
        await Assert.That(received.SessionId).IsEmpty();
        await Assert.That(received.Prompt).Contains(First).And.Contains(Experiment);
        await Assert.That(received.Prompt).DoesNotContain("source queued");
        var saved = Array.Find(store.Load().Conversations, static item => item.Branch is not null)!;
        await Assert.That(saved.Branch!.TaskId).IsEqualTo(firstId);
        branch.Branching.Visit!();
        await Assert.That(main.Selected).IsEqualTo(source);
    });

    /// <summary>A missing leader leaves the branch draft and original task intact.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MissingLeaderKeepsDraft() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var source = new ThreadViewModel(Summary(First), Guid.NewGuid(), static (_, _) => { }, new NoQueues());
        var store = new MasterStore(folder.Path);
        store.Save(new() { Conversations = [source.Capture()] });
        await using var main = new MainViewModel(store, store.Load(), themes, null, AvaloniaScheduler.Instance);
        var restored = main.Threads[0];
        restored.Branching.Open();
        restored.Branching.Prompt = Experiment;
        await restored.Branching.StartAsync();
        await Assert.That(restored.Branching.Message).Contains("No orchestrator");
        await Assert.That(restored.Branching.Prompt).IsEqualTo(Experiment);
        await Assert.That(main.Threads.Count).IsEqualTo(1);
    });

    /// <summary>The real master runs the experiment in its own project folder and protects queued work during cleanup.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StartsInSeparateWorktree() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var project = new ProjectInfo(Guid.NewGuid(), "Example", repository.Remote, [new(node.Settings.Id, repository.Root)]);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        await using var main = CreateMain(store, node, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.Prompt = First;
        await main.SendAsync();
        var source = main.Selected!;
        await Wait.UntilAsync(() => !source.IsActive);
        repository.Write(TestRepository.FileName, SourceWork);
        source.Branching.Open();
        source.Branching.Prompt = Experiment;
        source.Branching.UsesWorktree = true;
        source.Branching.Target = Path.Combine(Path.GetDirectoryName(repository.Root)!, ExperimentFolder);
        await source.Branching.StartAsync();
        await Assert.That(source.Branching.Message).IsEmpty();
        var branch = main.Selected!;
        await Assert.That(branch).IsNotEqualTo(source);
        await Wait.UntilAsync(() => !branch.IsActive);
        await Assert.That(branch.Project!.Id).IsNotEqualTo(project.Id);
        await Assert.That(node.Store.ReadCheckpoint(branch.TaskId).Request.SharedMemory).IsTrue();
        await Assert.That(branch.AllowCloudMemory).IsFalse();
        await Assert.That(node.Driver.Requests.ToArray()[^1].WorkingDirectory).IsEqualTo(source.Branching.Target);
        await Assert.That(branch.Branching.Folder).IsEqualTo(source.Branching.Target);
        await Assert.That(repository.Read(TestRepository.FileName)).IsEqualTo(SourceWork);
        branch.Queue.Add(new(branch.TaskId, "queued experiment"));
        await branch.Branching.CleanupAsync();
        await Assert.That(branch.Branching.Message).Contains("empty its queue");
        await Assert.That(Directory.Exists(source.Branching.Target)).IsTrue();
        branch.Queue.Remove(branch.Queue.Items[0]);
        await branch.Branching.CleanupAsync();
        await Assert.That(branch.Branching.Message).Contains("Worktree removed");
        await Assert.That(Directory.Exists(source.Branching.Target)).IsFalse();
        await Assert.That(repository.Read(TestRepository.FileName)).IsEqualTo(SourceWork);
    });

    /// <summary>Creating an experiment preserves source edits and cleanup preserves its committed branch.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WorktreeStartsAtHeadAndKeepsBranch()
    {
        using var repository = await TestRepository.CreateAsync();
        var sourceHead = await repository.GitAsync(ResolveReference, "HEAD");
        repository.Write(TestRepository.FileName, SourceEdit);
        var command = CreateWorktree(repository);
        var created = await repository.Service.RunAsync(command, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(created.Problem).IsEmpty();
        await Assert.That(created.Folder).IsEqualTo(command.Target);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(created.Folder, TestRepository.FileName))).StartsWith("one");
        await Assert.That(repository.Read(TestRepository.FileName)).IsEqualTo(SourceEdit);
        var removed = await repository.Service.RunAsync(command with { Action = ProjectAction.RemoveWorktree }, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(removed.Problem).IsEmpty();
        await Assert.That(Directory.Exists(command.Target)).IsFalse();
        await Assert.That(await repository.GitAsync(ResolveReference, command.Name)).IsEqualTo(sourceHead);
        await Assert.That(repository.Read(TestRepository.FileName)).IsEqualTo(SourceEdit);
    }

    /// <summary>Changed, staged, untracked and ignored files all prevent cleanup.</summary>
    /// <param name="kind">The kind of work to preserve.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("tracked")]
    [Arguments("staged")]
    [Arguments("untracked")]
    [Arguments("ignored")]
    internal async Task DirtyWorktreeIsKept(string kind)
    {
        using var repository = await TestRepository.CreateAsync();
        var command = CreateWorktree(repository);
        var created = await repository.Service.RunAsync(command, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(created.Problem).IsEmpty();
        var file = Path.Combine(command.Target, kind is "tracked" or "staged" ? TestRepository.FileName : "precious.txt");
        await File.WriteAllTextAsync(file, "precious");
        if (kind == "staged")
        {
            _ = await Git.ReadAsync(command.Target, ["add", "--", TestRepository.FileName], CancellationToken.None);
        }
        else if (kind == "ignored")
        {
            var common = await repository.GitAsync(ResolveReference, "--path-format=absolute", "--git-common-dir");
            await File.WriteAllTextAsync(Path.Combine(common, "info", "exclude"), "precious.txt\n");
        }

        var removed = await repository.Service.RunAsync(command with { Action = ProjectAction.RemoveWorktree }, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(removed.Problem).Contains("files were kept");
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo("precious");
    }

    /// <summary>Permissions, existing targets and main checkouts are protected.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnsafeWorktreesAreRefused()
    {
        using var repository = await TestRepository.CreateAsync();
        var command = CreateWorktree(repository);
        var denied = await repository.Service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(denied.Problem).Contains("read only");
        await Assert.That(Directory.Exists(command.Target)).IsFalse();
        var relative = await repository.Service.RunAsync(command with { Target = "relative" }, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(relative.Problem).Contains("absolute");
        var existing = await repository.Service.RunAsync(command with { Target = repository.Root }, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(existing.Problem).Contains("already exists");
        var nested = await repository.Service.RunAsync(command with { Target = Path.Combine(repository.Root, "nested") }, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(nested.Problem).Contains("outside the source");
        var main = await repository.Service.RunAsync(command with { Action = ProjectAction.RemoveWorktree, Target = repository.Root }, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(main.Problem).Contains("files were kept");
        await Assert.That(File.Exists(Path.Combine(repository.Root, TestRepository.FileName))).IsTrue();
    }

    /// <summary>Aliases to the source must not admit a nested experimental checkout.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NestedWorktreeThroughAliasIsRefused()
    {
        using var repository = await TestRepository.CreateAsync();
        var alias = $"{repository.Remote}.link";
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "/d", "/c", "mklink", "/J", alias, repository.Root },
            };
            var result = await ToolProcess.RunAsync(start, CancellationToken.None);
            await Assert.That(result.Code).IsEqualTo(0);
        }
        else
        {
            var parentAlias = $"{alias}-parent";
            _ = Directory.CreateSymbolicLink(parentAlias, Path.GetDirectoryName(repository.Root)!);
            _ = Directory.CreateSymbolicLink(alias, Path.Combine(parentAlias, Path.GetFileName(repository.Root)));
        }

        var command = CreateWorktree(repository) with { Target = Path.Combine(alias, "missing", ExperimentFolder) };
        var nested = await repository.Service.RunAsync(command, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(nested.Problem).Contains("outside the source");
        await Assert.That(Directory.Exists(command.Target)).IsFalse();
    }

    /// <summary>Cleanup cannot cross repository boundaries or bypass Git locks and read-only host policy.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnrelatedAndLockedWorktreesAreKept()
    {
        using var repository = await TestRepository.CreateAsync();
        using var other = await TestRepository.CreateAsync();
        var command = CreateWorktree(repository);
        var foreign = CreateWorktree(other) with { Name = command.Name };
        await Assert.That((await repository.Service.RunAsync(command, PermissionLevel.AutoEdit, CancellationToken.None)).Problem).IsEmpty();
        await Assert.That((await other.Service.RunAsync(foreign, PermissionLevel.AutoEdit, CancellationToken.None)).Problem).IsEmpty();
        var crossed = await repository.Service.RunAsync(command with { Action = ProjectAction.RemoveWorktree, Target = foreign.Target }, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(crossed.Problem).Contains("another repository");
        var removal = command with { Action = ProjectAction.RemoveWorktree };
        var denied = await repository.Service.RunAsync(removal, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(denied.Problem).Contains("read only");
        _ = await repository.GitAsync("worktree", "lock", "--reason", "test", "--", command.Target);
        var locked = await repository.Service.RunAsync(removal, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(locked.Problem).IsNotEmpty();
        await Assert.That(Directory.Exists(command.Target)).IsTrue();
        await Assert.That(Directory.Exists(foreign.Target)).IsTrue();
    }

    /// <summary>The form is named, reachable by keyboard and rendered using each theme.</summary>
    /// <param name="theme">The theme.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task KeyboardAndThemes(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var themes = new ThemeService(Application.Current!, theme);
        var project = new ProjectInfo(Guid.NewGuid(), "Example", string.Empty, []);
        var thread = new ThreadViewModel(Summary(First) with { Project = project, Leader = "Codex on Workstation" }, Guid.NewGuid(), static (_, _) => { }, new NoQueues());
        var view = new BranchView { DataContext = thread.Branching };
        var window = new Window { Content = view, Width = PictureWidth, Height = PictureHeight };
        window.Show();
        var open = view.FindControl<Button>("BranchConversation")!;
        await Assert.That(AutomationProperties.GetName(open)).IsEqualTo("Branch conversation");
        _ = open.Focus();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        await Assert.That(thread.Branching.IsOpen).IsTrue();
        window.UpdateLayout();
        var turn = view.FindControl<ComboBox>("SourceTurn")!;
        await Assert.That(AutomationProperties.GetName(turn)).IsEqualTo("Source conversation turn");
        await Assert.That(window.FocusManager!.GetFocusedElement()).IsEqualTo(turn);
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        var destination = view.FindControl<ComboBox>("HandoffAgent")!;
        await Assert.That(window.FocusManager.GetFocusedElement()).IsEqualTo(destination);
        await CheckMemoryKeyboardAsync(window, view);
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        var preview = view.FindControl<Expander>("HandoffPreview")!;
        await Assert.That(preview.IsKeyboardFocusWithin).IsTrue();
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        var prompt = view.FindControl<TextBox>("BranchPrompt")!;
        await Assert.That(window.FocusManager.GetFocusedElement()).IsEqualTo(prompt);
        await Assert.That(AutomationProperties.GetName(prompt)).IsEqualTo("Independent branch prompt");
        window.KeyTextInput(Experiment);
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        var separate = view.FindControl<CheckBox>("SeparateWorktree")!;
        await Assert.That(window.FocusManager.GetFocusedElement()).IsEqualTo(separate);
        await Assert.That(AutomationProperties.GetName(separate)).IsEqualTo("Use a separate Git worktree");
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        await Assert.That(thread.Branching.UsesWorktree).IsTrue();
        window.UpdateLayout();
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        var target = view.FindControl<TextBox>("TargetFolder")!;
        await Assert.That(window.FocusManager.GetFocusedElement()).IsEqualTo(target);
        await Assert.That(AutomationProperties.GetName(target)).IsEqualTo("Experimental worktree target folder");
        window.KeyTextInput(OperatingSystem.IsWindows() ? @"C:\Experiments\example" : "/home/user/experiments/example");
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        var start = view.FindControl<Button>("StartBranch")!;
        await Assert.That(window.FocusManager.GetFocusedElement()).IsEqualTo(start);
        await Assert.That(AutomationProperties.GetName(start)).IsEqualTo("Start independent branch task");
        await Pictures.SaveAsync(window, $"issue-7-branch-{theme}");
        preview.IsExpanded = true;
        thread.Branching.Summary = "Keep the original workspace intact.";
        window.UpdateLayout();
        preview.BringIntoView();
        await Pictures.SaveAsync(window, $"handoff-{theme}");
        window.Close();
    });

    /// <summary>Checks the tab order and the dependency between memory and cloud consent.</summary>
    /// <param name="window">The active window.</param>
    /// <param name="view">The branch form.</param>
    /// <returns>The keyboard checks.</returns>
    private static async Task CheckMemoryKeyboardAsync(Window window, BranchView view)
    {
        var memory = view.FindControl<CheckBox>("BranchMemory")!;
        var cloud = view.FindControl<CheckBox>("BranchCloud")!;
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        await Assert.That(window.FocusManager!.GetFocusedElement()).IsEqualTo(memory);
        await Assert.That(memory.IsChecked).IsTrue();
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        await Assert.That(cloud.IsEnabled).IsFalse();
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
        await Assert.That(window.FocusManager.GetFocusedElement()).IsEqualTo(cloud);
        await Assert.That(cloud.IsChecked).IsFalse();
    }

    /// <summary>Creates a task summary.</summary>
    /// <param name="prompt">The request.</param>
    /// <returns>The summary.</returns>
    private static RunSummary Summary(string prompt) => new(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Completed, prompt);

    /// <summary>Creates an experiment command in the temporary repository's parent.</summary>
    /// <param name="repository">The source.</param>
    /// <returns>The command.</returns>
    private static ProjectCommand CreateWorktree(TestRepository repository) => new(ProjectAction.CreateWorktree, repository.Root)
    {
        Name = $"{BranchWorktrees.Prefix}{Guid.NewGuid():N}",
        Target = Path.Combine(Path.GetDirectoryName(repository.Root)!, ExperimentFolder),
    };

    /// <summary>Connects a real isolated test host to a master.</summary>
    /// <param name="store">The temporary settings.</param>
    /// <param name="node">The isolated host.</param>
    /// <param name="themes">The test theme.</param>
    /// <returns>The master.</returns>
    private static MainViewModel CreateMain(MasterStore store, TestNode node, ThemeService themes) =>
        new(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);
}
