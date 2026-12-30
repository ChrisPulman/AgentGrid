// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests notifications, scheduled tasks, tasks without a project and commit messages with the real window and a real host.</summary>
[NotInParallel]
internal sealed class AttentionTests
{
    /// <summary>The page with the scheduled tasks.</summary>
    private const int SchedulePage = 5;

    /// <summary>The page with the notifications.</summary>
    private const int NoticePage = 6;

    /// <summary>A name for a project.</summary>
    private const string Shop = "shop";

    /// <summary>The message that the agent writes.</summary>
    private const string Written = "Explain the second line";

    /// <summary>The name of the host.</summary>
    private const string Studio = "Studio PC";

    /// <summary>The title of a notice with a question.</summary>
    private const string Asks = "A question for you";

    /// <summary>A task of the project and one without.</summary>
    private const int Both = 2;

    /// <summary>Little disk space in gigabytes.</summary>
    private const int Low = 5;

    /// <summary>A lot of disk space in gigabytes.</summary>
    private const int Plenty = 900;

    /// <summary>A time after the first run of a task.</summary>
    private static readonly TimeSpan _laterToday = TimeSpan.FromHours(3);

    /// <summary>A time after the second run of a task.</summary>
    private static readonly TimeSpan _later = TimeSpan.FromDays(2);

    /// <summary>The sound gets louder with its volume, and is silent without one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SoundFollowsTheVolume()
    {
        const int Half = 50;
        var (silent, half, loud) = (FindPeak(Chime.Create(0)), FindPeak(Chime.Create(Half)), FindPeak(Chime.Create(NoticeSettings.MaxVolume)));
        await Assert.That(silent).IsEqualTo(0);
        await Assert.That(half).IsGreaterThan(0).And.IsLessThan(loud);
        await Assert.That(loud).IsLessThan(short.MaxValue);
        await Assert.That(Chime.Create(Half).AsSpan().StartsWith("RIFF"u8)).IsTrue();
    }

    /// <summary>The user hears about questions and ends, but not about the task on the screen or what they have turned off.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task UserIsTold() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        var notifier = new FakeNotifier();
        main.Attention.Notifier = notifier;
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        const int Quiet = 25;
        main.Attention.Volume = Quiet;
        main.Ask($"{FakeDriver.PlanMark}{{\"tasks\":[{{\"id\":\"a\",\"title\":\"Write a file\",\"prompt\":\"{FakeDriver.AskPrompt}\"}}]}}\n.");
        await Wait.UntilAsync(() => notifier.Notices.Count == 1);
        await Assert.That((notifier.Notices[0].Title, notifier.Notices[0].IsUrgent)).IsEqualTo((Asks, true));
        await Assert.That(notifier.Sounds).IsEquivalentTo([Quiet]);
        var thread = main.Threads[0];
        main.StartNew();
        notifier.Notices[0].Open();
        await Assert.That(main.Selected).IsEqualTo(thread);

        main.Attention.IsAudible = false;
        thread.Questions.Accept();
        await Wait.UntilAsync(() => notifier.Notices.Count > 1);
        await Assert.That(notifier.Notices[1].Title).IsEqualTo("A task is done");
        await Assert.That(notifier.Sounds).HasSingleItem();

        // The user looks at this one.
        notifier.IsWatched = true;
        main.Ask("watched");
        await Wait.UntilAsync(() => main.Threads.Count > 1 && !main.Threads[0].IsActive);
        notifier.IsWatched = false;
        main.Attention.IncludesDone = false;
        main.Ask("not wanted");
        await Wait.UntilAsync(() => main.Threads.Count > 2 && !main.Threads[0].IsActive);
        node.Driver.Failure = RunFailure.Refused;
        main.Ask("fails");
        await Wait.UntilAsync(() => notifier.Notices.Count > 2);
        await Assert.That(notifier.Notices[^1].Title).StartsWith("A task has failed");

        // The choice and the end of old tasks survive a restart, and nothing is told twice.
        var saved = new MasterStore(folder.Path).Load();
        await Assert.That(saved.Notices).IsEqualTo(new() { IsAudible = false, IncludesDone = false, Volume = Quiet });
        await using var next = CreateMain(node, folder, themes);
        var second = new FakeNotifier();
        next.Attention.Notifier = second;
        await Wait.UntilAsync(() => next.Threads.Count == main.Threads.Count);
        await Task.Delay(TimeSpan.FromSeconds(1));
        await Assert.That(second.Notices).IsEmpty();
    });

    /// <summary>Notices are shown one below the other and lead to their tasks.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NoticesAreShown() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        await using var main = CreateMain(node, folder, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var opened = 0;
        var question = new Notice(Asks, "Rename the service\nCodex on Studio PC asks", () => opened++, IsUrgent: true);
        var notices = new NoticeWindow(window);
        notices.Show();
        notices.Add(question);
        notices.Add(new("Low disk space on Studio PC", "Only 6.2 GB of disk space are left on Studio PC. Make room before its agents have to stop.", static () => { }, IsUrgent: true));
        await Pictures.SaveAsync(notices, "guide-notices");
        await Assert.That(notices.IsActive).IsFalse();
        notices.Open(question);
        await Assert.That((opened, notices.IsVisible)).IsEqualTo((1, true));

        using var publisher = new TestPublisher();
        main.Release.Source = new(
            folder.Path,
            static (_, _) => Task.FromResult<Uri?>(new($"https://github.com/tag/v{TestPublisher.Newer}")),
            static (_, _) => throw new HttpRequestException("No line."),
            publisher.Trust);
        await main.Release.CheckAsync();
        await Assert.That(main.Release.IsShown).IsTrue();
        await Pictures.SaveAsync(window, "release-available");
        await main.Release.UpdateAsync();
        await Assert.That(main.Release.IsByHand).IsTrue();
        await Assert.That(main.Release.Text).Contains("No line.");
        main.Settings.Page = NoticePage;
        main.Settings.Open();
        await Pictures.SaveAsync(window, "settings-notifications");
        window.Close();
        await Assert.That(notices.IsVisible).IsFalse();
    });

    /// <summary>Pending questions fit the work area and survive collapse and status turnover.</summary>
    /// <returns>The layout checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StackedNotices() => HeadlessApp.RunAsync(static async () =>
    {
        const int decks = 4;
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var owner = new Window();
        var notices = new NoticeWindow(owner);
        var sent = false;
        var lane = new LaneViewModel(new(Guid.NewGuid(), 1), new("Build", "Agent", Studio, string.Empty, "Compile"));
        var pending = new List<QuestionDeckViewModel>();
        notices.Show();
        try
        {
            for (var index = 0; index < decks; index++)
            {
                var deck = new QuestionDeckViewModel(_ => sent = true);
                deck.Add(new(lane, 1, new(new("Question", "Which color?"), FakeDriver.Questions)));
                pending.Add(deck);
                notices.Add(new(deck.NoticeTitle, $"Build {index}", static () => { }, IsUrgent: true) { Questions = deck });
            }

            var viewport = notices.FindControl<ScrollViewer>("Viewport")!;
            var stack = notices.FindControl<Expander>("Stack")!;
            var list = notices.FindControl<ItemsControl>("List")!;
            await Pictures.SaveAsync(notices, "notice-stack");
            await Assert.That(viewport.Extent.Height).IsGreaterThan(viewport.Viewport.Height);
            await Assert.That(notices.Position.Y).IsGreaterThanOrEqualTo(0);
            await Assert.That(notices.ClientSize.Height).IsLessThanOrEqualTo(notices.MaxHeight);
            pending[0].Current!.Own = "Keep this reply";
            stack.IsExpanded = false;
            for (var index = 0; index <= decks; index++)
            {
                notices.Add(new("Build complete", $"Result {index}", static () => { }, IsUrgent: false));
            }

            await Assert.That(stack.IsExpanded).IsFalse();
            await Assert.That(stack.Header).IsEqualTo("AgentGrid · 8 notifications");
            await Assert.That(list.ItemCount).IsEqualTo(decks + decks);
            stack.IsExpanded = true;
            viewport.ScrollToEnd();
            await Pictures.SaveAsync(notices, "notice-stack-end");
            await Assert.That(viewport.Offset.Y).IsGreaterThan(0);
            await Assert.That(pending[0].Current!.Own).IsEqualTo("Keep this reply");
            foreach (var deck in pending)
            {
                deck.Clear();
            }

            await Assert.That(list.ItemCount).IsEqualTo(decks);
            await Assert.That(sent).IsFalse();
        }
        finally
        {
            notices.Close();
            owner.Close();
        }
    });

    /// <summary>The user answers a question in the notice while the window is hidden. The notice goes away then.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task QuestionIsAnsweredInTheNotice() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode(Studio);
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        var notifier = new FakeNotifier();
        main.Attention.Notifier = notifier;
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        node.Driver.Answers.Enqueue("""
            ```agentgrid
            {"questions":[{"title":"Database","question":"Which database should the shop use?",
            "options":[{"label":"SQLite","description":"One file, nothing to install"},{"label":"PostgreSQL","description":"For many users","recommended":true}]}]}
            ```
            """);
        main.Ask("Build the shop");
        await Wait.UntilAsync(() => notifier.Notices.Count == 1);
        var questions = main.Threads[0].Questions;
        await Assert.That(notifier.Notices[0].Questions).IsEqualTo(questions);

        var window = new MainWindow { DataContext = main };
        var notices = new NoticeWindow(window);
        notices.Show();
        notices.Add(notifier.Notices[0]);
        notices.Add(notifier.Notices[0]);
        await Pictures.SaveAsync(notices, "guide-question");
        await Assert.That(window.IsVisible).IsFalse();
        var extra = new ApprovalViewModel(questions.Current!.Approval.Lane, 1, new(new("Question", "Choose a target"), FakeDriver.Questions));
        questions.Add(extra);
        await Assert.That(questions.NoticeTitle).IsEqualTo("4 questions for you");
        questions.Remove(extra);
        await Assert.That(questions.NoticeTitle).IsEqualTo(Asks);
        await Assert.That(questions.Current!.Options[0].Label).IsEqualTo("PostgreSQL");
        questions.Current.Options[1].IsChosen = true;
        questions.Accept();
        await Wait.UntilAsync(() => !questions.HasQuestions && !main.Threads[0].IsActive);
        await Assert.That(notices.IsVisible).IsFalse();
        RunRequest[] turns = [.. node.Driver.Requests];
        await Assert.That(turns[^1].Prompt).Contains("SQLite");

        // The other way is to open the program.
        var next = new NoticeWindow(window);
        next.Show();
        next.Add(new(Asks, "Rename the service", static () => { }, IsUrgent: true));
        next.Open(new(Asks, "Rename the service", static () => { }, IsUrgent: true));
        await Assert.That(window.IsVisible).IsTrue();
        window.Close();
    });

    /// <summary>The user hears once that the program goes on without its window.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task TrayIsExplainedOnce() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        var notifier = new FakeNotifier();
        main.Attention.Notifier = notifier;
        await Assert.That(main.StaysOpen).IsTrue();
        main.ShowTrayNotice();
        main.ShowTrayNotice();
        await Assert.That(notifier.Notices).HasSingleItem();
        main.StaysOpen = false;
        await Assert.That(new MasterStore(folder.Path).Load().StaysOpen).IsFalse();
    });

    /// <summary>A missing project requires an explicit replacement before a schedule can be saved.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MissingScheduleProjectRequiresSelection() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode(Studio);
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        var time = new ManualTime();
        var owner = new FakeScheduleOwner();
        var task = new ScheduledTask(Guid.NewGuid(), "Review changes", ScheduleRepeat.Daily, time.GetLocalNow().DateTime) { ProjectId = Guid.NewGuid() };
        var schedule = new ScheduleViewModel(owner, main.Projects, [task], time);
        var item = schedule.Items[0];
        await Assert.That(item.Detail).Contains("Project unavailable");
        schedule.Change(item);
        await Assert.That(schedule.Project).IsNull();
        schedule.Prompt = "Review recent changes";
        schedule.Save();
        await Assert.That(schedule.Problem).Contains("original project");
        await Assert.That(owner.Saved).IsEmpty();
        await Assert.That(item.Task.ProjectId).IsEqualTo(task.ProjectId);
        schedule.Project = main.Projects.Items[0];
        schedule.Save();
        await Assert.That(owner.Saved[0].ProjectId).IsEqualTo(Guid.Empty);
    });

    /// <summary>A scheduled task starts when it is due, and only once.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ScheduledTaskStarts() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode(Studio);
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var time = new ManualTime();
        var owner = new FakeScheduleOwner { Problem = "Waits." };
        var schedule = new ScheduleViewModel(owner, main.Projects, [], time);
        schedule.Add();
        schedule.Save();
        await Assert.That(schedule.Problem).Contains("Say what");
        schedule.Prompt = "water the plants";
        schedule.Save();
        await Assert.That(schedule.Items).HasSingleItem();
        time.Advance(_laterToday);
        schedule.Check();
        await Assert.That(schedule.Items[0].Problem).IsEqualTo(owner.Problem);
        owner.Problem = string.Empty;
        schedule.Check();
        schedule.Check();
        await Assert.That(owner.Started).HasSingleItem();
        await Assert.That(owner.Saved).HasSingleItem();
        await Assert.That(owner.Saved[0].Last).IsEqualTo(time.GetUtcNow());
        await Assert.That(owner.Saved[0].Next!.Value).IsGreaterThan(time.GetUtcNow());

        schedule.Items[0].IsEnabled = false;
        time.Advance(_later);
        schedule.Check();
        await Assert.That(owner.Started).HasSingleItem();

        main.Schedule.Add();
        main.Schedule.Prompt = "Update the packages, run all tests and open a pull request";
        main.Schedule.IsGoal = true;
        main.Schedule.Repeat = (int)ScheduleRepeat.Weekdays;
        main.Schedule.Save();
        await Assert.That(main.Schedule.Items[0].Duty).EndsWith(" starts it");
        main.Schedule.Add();
        main.Settings.ShowSchedule();
        await Assert.That(main.Settings.Page).IsEqualTo(SchedulePage);
        await Pictures.SaveAsync(window, "guide-schedule");
        window.Close();
    });

    /// <summary>A prompt without a project starts a task of its own, also while a task of a project is shown.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NoProjectIsATaskOfItsOwn() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var path = Directory.CreateDirectory(Path.Combine(folder.Path, Shop)).FullName;
        main.Projects.Open(new(Guid.NewGuid(), Shop, string.Empty, [new(node.Settings.Id, path)]));
        main.Ask("in the shop");
        await Wait.UntilAsync(() => main.Threads.Count == 1 && !main.Threads[0].IsActive);

        main.Projects.Selected = main.Projects.Items[0];
        main.Composer.Prompt = "without a project";
        main.Composer.IsGoal = true;
        await main.SendAsync();
        await Assert.That(main.Threads.Count).IsEqualTo(Both);
        await Assert.That(main.Threads[0].Project).IsNull();
        await Assert.That(main.Threads[1].Project!.Name).IsEqualTo(Shop);
        await Assert.That(main.Tasks.Groups[0].Name).IsEqualTo(ProjectViewModel.NoneName);
        await Assert.That(main.Composer.IsGoal).IsFalse();
        await Wait.UntilAsync(() => node.Driver.Requests.Count > 1);
        await Assert.That(node.Driver.Requests.ToArray()[1].Instructions).Contains("Goal reached");
        main.Stop();
        await Wait.UntilAsync(() => !main.Threads[0].IsActive);

        // The same project continues the conversation.
        main.Composer.Prompt = "and again";
        await main.SendAsync();
        await Assert.That(main.Threads.Count).IsEqualTo(Both);
        await Wait.UntilAsync(() => !main.Threads[0].IsActive);
    });

    /// <summary>An agent writes the message for the ticked files, and without one the files are named.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CommitMessageIsWritten() => HeadlessApp.RunAsync(static async () =>
    {
        using var repository = await TestRepository.CreateAsync();
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        repository.Write(TestRepository.FileName, "one\nchanged\nthree\n");
        repository.Write("other.txt", "secret plan\n");
        main.Projects.Open(new(Guid.NewGuid(), Shop, string.Empty, [new(node.Settings.Id, repository.Root)]));
        var project = main.Projects.Selected;
        await Wait.UntilAsync(() => project.Changes.Count == 2);
        foreach (var change in project.Changes)
        {
            change.IsChosen = change.Path == TestRepository.FileName;
        }

        node.Driver.Answers.Enqueue($"```\n{Written}\n```");
        await project.WriteMessageAsync();
        await Assert.That((project.Message, project.IsWriting, project.Problem)).IsEqualTo((Written, false, string.Empty));
        await Assert.That(main.Threads).IsEmpty();
        var request = node.Driver.Requests.ToArray()[0];
        await Assert.That((request.Permission, request.Effort, request.WorkingDirectory)).IsEqualTo((PermissionLevel.ReadOnly, "low", repository.Root));
        await Assert.That(request.Prompt).Contains("+changed").And.DoesNotContain("secret plan").And.DoesNotContain("other.txt");

        node.Driver.Failure = RunFailure.Refused;
        await project.WriteMessageAsync();
        await Assert.That(project.Message).IsEqualTo($"Update {TestRepository.FileName}");
        await Assert.That(project.Note).Contains("only names the files");
    });

    /// <summary>A computer without disk space is marked, and the user hears about it.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LowDiskIsShown() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode(Studio);
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        var notifier = new FakeNotifier();
        main.Attention.Notifier = notifier;
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        await Assert.That(main.Hosts[0].IsDiskLow).IsFalse();
        node.Sampler.FreeDisk = Low;
        await Wait.UntilAsync(() => main.Hosts[0].Disk == DiskState.Low);
        await Assert.That(notifier.Notices).HasSingleItem();
        await Assert.That(notifier.Notices[0].Title).IsEqualTo("Low disk space on Studio PC");
        await Pictures.SaveAsync(window, "disk-low");

        node.Sampler.FreeDisk = 1;
        await Wait.UntilAsync(() => main.Hosts[0].Disk == DiskState.Full);
        await Assert.That(main.Hosts[0].DiskWarning).Contains("no agent works on Studio PC");
        main.Ask("needs room");
        await Wait.UntilAsync(() => Array.Exists([.. notifier.Notices], static notice => notice.Title == "A task is paused"));
        await Assert.That(main.Threads[0].StateText).StartsWith("Paused");
        await Pictures.SaveAsync(window, "disk-full");
        node.Sampler.FreeDisk = Plenty;
        await Wait.UntilAsync(() => !main.Threads[0].IsActive);
        await Assert.That(main.Threads[0].Main.Phase).IsEqualTo(RunPhase.Completed);
        window.Close();
    });

    /// <summary>Creates a master for this machine.</summary>
    /// <param name="node">The node of this machine.</param>
    /// <param name="folder">Where the master keeps its settings.</param>
    /// <param name="themes">The theme.</param>
    /// <returns>The master.</returns>
    private static MainViewModel CreateMain(TestNode node, TestFolder folder, ThemeService themes)
    {
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        var store = new MasterStore(folder.Path);
        return new(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
    }

    /// <summary>Finds the height of the loudest sample.</summary>
    /// <param name="file">The sound.</param>
    /// <returns>The height.</returns>
    private static int FindPeak(byte[] file)
    {
        var peak = 0;
        for (var place = Chime.HeaderSize; place < file.Length; place += sizeof(short))
        {
            peak = Math.Max(peak, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(file.AsSpan(place))));
        }

        return peak;
    }
}
