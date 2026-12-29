// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Teams;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks that Teams operations preserve desktop state and current question identity.</summary>
[NotInParallel]
internal sealed class TeamsHostTests
{
    /// <summary>The worker display name.</summary>
    private const string WorkerName = "Worker";

    /// <summary>The permission tool.</summary>
    private const string ShellName = "Shell";

    /// <summary>The complete permitted command.</summary>
    private const string BuildCommand = "build";

    /// <summary>The worker lane used for formatting.</summary>
    private const int WorkerLane = 3;

    /// <summary>A different worker lane.</summary>
    private const int OtherLane = 2;

    /// <summary>The initial permission identity.</summary>
    private const int ApprovalNumber = 2;

    /// <summary>A later permission identity.</summary>
    private const int NextApprovalNumber = 3;

    /// <summary>Worker context is addressed through the leader without changing lane selection.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WorkerContextUsesStableAssignment()
    {
        var worker = new LaneViewModel(new(Guid.NewGuid(), WorkerLane), new("Implement\nfeature", WorkerName, "PC", "model", "private prompt") { AssignmentId = "feature", WorkerLabel = "Builder" });
        var message = MainViewModel.TeamsWorkerMessage(worker, "Use blue");
        await Assert.That(message).Contains("AgentGrid worker context");
        await Assert.That(message).Contains("Builder · feature");
        await Assert.That(message).Contains("Implement feature");
        await Assert.That(message).EndsWith("\nUse blue");
        await Assert.That(message).DoesNotContain("private prompt");
    }

    /// <summary>Question identities distinguish lanes, turns and question numbers.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ApprovalIdentityIsIndependentOfDraft()
    {
        var run = Guid.NewGuid();
        var lane = new LaneViewModel(new(run, 1), new("Work", WorkerName, "PC", string.Empty, string.Empty));
        var approval = new ApprovalViewModel(lane, ApprovalNumber, new(new(ShellName, BuildCommand), []));
        var before = MainViewModel.TeamsApprovalId(approval);
        approval.Questions[0].Own = "unsent draft";
        await Assert.That(MainViewModel.TeamsApprovalId(approval)).IsEqualTo(before);
        await Assert.That(MainViewModel.TeamsApprovalId(new(lane, NextApprovalNumber, new(new(ShellName, BuildCommand), [])))).IsNotEqualTo(before);
        var other = new LaneViewModel(new(run, OtherLane), new("Work", WorkerName, "PC", string.Empty, string.Empty));
        await Assert.That(MainViewModel.TeamsApprovalId(new(other, ApprovalNumber, new(new(ShellName, BuildCommand), [])))).IsNotEqualTo(before);
    }

    /// <summary>Remote permissions require the complete action and reject credential material.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnsafePermissionsRequireDesktopReview()
    {
        const int Oversized = 2100;
        const int CredentialLength = 32;
        var lane = new LaneViewModel(new(Guid.NewGuid(), 0), new("Work", WorkerName, "PC", string.Empty, string.Empty));
        await Assert.That(MainViewModel.TeamsPermissionSafe(new(lane, 1, new(new(ShellName, BuildCommand), [])))).IsTrue();
        await Assert.That(MainViewModel.TeamsPermissionSafe(new(lane, 1, new(new(ShellName, new string('x', Oversized)), [])))).IsFalse();
        var secret = $"Authorization: Bearer {new string('a', CredentialLength)}";
        await Assert.That(MainViewModel.TeamsPermissionSafe(new(lane, 1, new(new(ShellName, secret), [])))).IsFalse();
        await Assert.That(MainViewModel.TeamsPermissionSafe(new(lane, 1, new(new("Question", "Choose"), FakeDriver.Questions)))).IsFalse();
    }

    /// <summary>Remote task start uses the project and leaves the desktop composer untouched.</summary>
    /// <returns>The headless test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LaunchKeepsDesktopDraft() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var theme = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        var project = new ProjectInfo(Guid.NewGuid(), "Teams project", string.Empty, [new(node.Settings.Id, node.Folder)]);
        store.Save(new() { Projects = [project], ProjectId = Guid.Empty });
        await using var main = new MainViewModel(store, store.Load(), theme, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.Prompt = "Desktop draft";
        var selected = main.Projects.Selected;
        var host = (ITeamsHost)main;
        await Assert.That(host.Projects().Length).IsEqualTo(1);
        var task = host.Start(project.Id, "Teams task", true, Guid.Empty);
        await Wait.UntilAsync(() => !node.Driver.Requests.IsEmpty);
        await Assert.That(main.Composer.Prompt).IsEqualTo("Desktop draft");
        await Assert.That(main.Projects.Selected).IsEqualTo(selected);
        await Assert.That(main.Threads[0].SharedMemory).IsTrue();
        await Assert.That(main.Threads[0].AllowCloudMemory).IsFalse();
        await Assert.That(host.Inspect(task)).IsNotNull();
        await Assert.That(host.Inspect(Guid.NewGuid())).IsNull();
        await Assert.That(host.Decide(task, "stale", true)).IsFalse();
        await Assert.That(host.Steer(task, int.MaxValue, "Unknown worker")).IsFalse();
        await Wait.UntilAsync(() => !main.Threads[0].IsActive);
        await Assert.That(host.Steer(task, 0, "Finished task")).IsFalse();
        await Assert.That(main.Threads[0].Queue.Items.Count).IsEqualTo(0);
    });
}
