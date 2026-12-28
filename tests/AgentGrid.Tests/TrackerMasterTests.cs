// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Trackers;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises the planning surface, scoped drafts and approved writes.</summary>
internal sealed class TrackerMasterTests
{
    /// <summary>Test account.</summary>
    private const string Key = "account-a";

    /// <summary>Configured board.</summary>
    private const string Target = "organization:sample/app:5";

    /// <summary>Original work item.</summary>
    private static readonly TrackerItem _first = new("1", "APP-23", "Restore keyboard navigation", "Keep focus in the active pane.", "In progress", "v1", "https://example.org/23");

    /// <summary>Exercises a full Master window and launches one isolated planning task.</summary>
    /// <returns>The window test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PlanningWindow() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var project = new TestFolder();
        using var tree = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Orchestrators[0].IsReady);
        var info = new ProjectInfo(Guid.NewGuid(), "Desktop client", string.Empty, [new(node.Settings.Id, project.Path)]);
        var entry = new WorktreeEntry(Guid.NewGuid(), project.Path, tree.Path, "feature/keyboard", new(), false, false);
        new WorktreeStore(folder.Path).Save(entry);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var tracker = new Service();
        var clock = new ManualTime();
        using var model = new TrackerBoard(main, info, TrackerKind.GitHub, tracker, clock) { Target = Target, Credential = Key };
        var planning = new TrackerWindow(main, info) { DataContext = model };
        planning.Show(window);
        try
        {
            await VerifyLimitAsync(model, tracker, clock);
            await VerifyEditorAsync(model, tracker, planning);
            await VerifyOverviewAsync(main, info, model, clock);
            model.Tree = model.Trees[0];
            model.SaveLink(false);
            model.Agent = model.Agents[0];
            model.ReviewTask();
            await Assert.That(model.Confirm.Text).Contains(tree.Path);
            model.Confirm.Accept();
            await Wait.UntilAsync(() => !node.Driver.Requests.IsEmpty);
            await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
            using var restored = new TrackerBoard(main, info, TrackerKind.GitHub, tracker, clock) { Target = Target, Credential = Key };
            await restored.RefreshAsync();
            restored.Select(restored.Results[0]);
            await Assert.That(restored.Tree?.Id).IsEqualTo(entry.Id);
            await Assert.That(restored.Link).IsNotEmpty();
        }
        finally
        {
            planning.Close();
            window.Close();
        }
    });

    /// <summary>Drafts cannot cross account or project boundaries and stale local edits fail.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task IsolatedNotes()
    {
        using var folder = new TestFolder();
        var store = new TrackerStore(folder.Path, Guid.NewGuid());
        var account = new TrackerAccount(TrackerKind.GitHub, Target, Key, string.Empty, string.Empty);
        var blank = store.Load(account, _first.Id);
        var next = blank with { Draft = new(_first.Id, "Local edit", "Private", _first.Revision), Worktree = Guid.NewGuid() };
        store.Save(account, _first.Id, blank, next);
        await Assert.That(store.Load(account, _first.Id)).IsEqualTo(next);
        await Assert.That(store.Load(account with { Secret = "other" }, _first.Id)).IsEqualTo(blank);
        await Assert.That(store.Load(account with { Target = "different" }, _first.Id)).IsEqualTo(blank);
        await Assert.That(new TrackerStore(folder.Path, Guid.NewGuid()).Load(account, _first.Id)).IsEqualTo(blank);
        await Assert.That(() => store.Save(account, _first.Id, blank, next)).Throws<IOException>();
        await Assert.That(account.ToString()).DoesNotContain(Key);
    }

    /// <summary>Verifies results stay attached to the correct credential and editor.</summary>
    /// <param name="main">Profile owner.</param>
    /// <param name="info">Project scope.</param>
    /// <param name="model">First connection.</param>
    /// <param name="clock">Test clock.</param>
    /// <returns>The assertions.</returns>
    private static async Task VerifyOverviewAsync(MainViewModel main, ProjectInfo info, TrackerBoard model, ManualTime clock)
    {
        var second = new Service();
        using var other = new TrackerBoard(main, info, TrackerKind.Linear, second, clock) { Credential = Key, Target = Target };
        await VerifyLimitAsync(other, second, clock);
        const int matchCount = 2;
        var overview = new TrackerOverview([model, other]) { Search = "APP-23" };
        await Assert.That(overview.Matches.Length).IsEqualTo(matchCount);
        var previous = model.Selected;
        model.Select(overview.Matches[1].Item);
        await Assert.That(model.Selected).IsEqualTo(previous);
        other.Select(null);
        other.Title = "Create issue";
        other.ReviewWrite();
        other.Clear();
        other.Confirm.Accept();
        await Assert.That(second.Writes).IsZero();
        await Assert.That(other.Results).IsEmpty();
        await Assert.That(other.Credential).IsEmpty();
    }

    /// <summary>Checks manual recovery after rate limiting.</summary>
    /// <param name="model">Editor.</param>
    /// <param name="service">Tracker.</param>
    /// <param name="clock">Service clock.</param>
    /// <returns>The assertions.</returns>
    private static async Task VerifyLimitAsync(TrackerBoard model, Service service, ManualTime clock)
    {
        const int afterRetry = 2;
        const int states = 3;
        service.Limit = clock.GetUtcNow().AddMinutes(1);
        await model.RefreshAsync();
        await model.RefreshAsync();
        await Assert.That(service.Reads).IsEqualTo(1);
        clock.Advance(TimeSpan.FromMinutes(afterRetry));
        await model.RefreshAsync();
        await Assert.That(service.Reads).IsEqualTo(afterRetry);
        await Assert.That(model.Columns.Length).IsEqualTo(states);
    }

    /// <summary>Checks filtering, draft conflicts, approval cancellation and submission.</summary>
    /// <param name="model">Editor.</param>
    /// <param name="service">Tracker.</param>
    /// <param name="window">Master dialog.</param>
    /// <returns>The assertions.</returns>
    private static async Task VerifyEditorAsync(TrackerBoard model, Service service, TrackerWindow window)
    {
        model.Search = "FOCUS";
        await Assert.That(model.Results.Length).IsEqualTo(1);
        model.Select(model.Results[0]);
        model.Search = string.Empty;
        await Pictures.SaveAsync(window, "tracker-board");
        model.Board = false;
        await Pictures.SaveAsync(window, "tracker-list");
        model.Title = "Local draft";
        model.SaveDraft(false);
        service.First = _first with { Revision = "v2" };
        await model.RefreshAsync();
        model.ReviewWrite();
        await Assert.That(model.Confirm.IsOpen).IsFalse();
        await Assert.That(model.Status).Contains("changed");
        model.SaveDraft(true);
        model.Title = "Updated title";
        model.ReviewWrite();
        model.Confirm.Cancel();
        await Assert.That(service.Writes).IsZero();
        model.ReviewWrite();
        await Assert.That(model.Confirm.Text).Contains(model.Title);
        model.Confirm.Accept();
        await Wait.UntilAsync(() => !model.Busy);
        await Assert.That(service.Writes).IsEqualTo(1);
    }

    /// <summary>In-memory remote board.</summary>
    private sealed class Service : ITracker
    {
        /// <summary>Gets or sets the first issue.</summary>
        internal TrackerItem First { get; set; } = _first;

        /// <summary>Gets or sets the pending throttle.</summary>
        internal DateTimeOffset Limit { get; set; }

        /// <summary>Gets the read count.</summary>
        internal int Reads { get; private set; }

        /// <summary>Gets the update count.</summary>
        internal int Writes { get; private set; }

        /// <inheritdoc/>
        public Task<TrackerItem[]> ReadAsync(TrackerAccount account, CancellationToken token)
        {
            Reads++;
            return Reads == 1
                ? Task.FromException<TrackerItem[]>(new TrackerLimitException(Limit))
                : Task.FromResult<TrackerItem[]>([
                First,
                First with { Id = "2", Key = "APP-24", Title = "Document project setup", Body = string.Empty, Status = "Ready" },
                First with { Id = "3", Key = "APP-25", Title = "Simplify the sign-in flow", Body = string.Empty, Status = "Done" },
                First with { Id = "4", Key = "APP-26", Title = "Add keyboard shortcuts", Body = string.Empty },
            ]);
        }

        /// <inheritdoc/>
        public Task<TrackerItem> WriteAsync(TrackerAccount account, TrackerDraft draft, CancellationToken token)
        {
            Writes++;
            First = First with { Title = draft.Title, Body = draft.Body };
            return Task.FromResult(First);
        }
    }
}
