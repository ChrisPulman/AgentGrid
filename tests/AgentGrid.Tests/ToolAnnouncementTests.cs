// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia.Automation;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Tests content-free tool announcements across selected-thread lanes.</summary>
internal sealed class ToolAnnouncementTests
{
    /// <summary>First spoken label without command details.</summary>
    private const string FirstCall = "Tool call 1 in orchestrator.";

    /// <summary>The expected pair of announcements.</summary>
    private const int Pair = 2;

    /// <summary>The dedicated live region honors urgency and seeds selection changes silently.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LiveRegionHonorsModeAndSelection() => HeadlessApp.RunAsync(static async () =>
    {
        const int Width = 800;
        const int Height = 600;
        var thread = CreateThread();
        using var view = new ThreadView { DataContext = thread };
        var region = (TextBlock)((DockPanel)view.Content!).Children[0];
        var window = new Window { Content = view, Width = Width, Height = Height };
        window.Show();
        window.UpdateLayout();
        await Assert.That(AutomationProperties.GetLiveSetting(region)).IsEqualTo(AutomationLiveSetting.Polite);
        AddTool(thread, thread.Main.Key);
        await Assert.That(region.Text).IsEqualTo(FirstCall);
        view.ToolAnnouncements = ToolAnnouncementMode.Off;
        AddTool(thread, thread.Main.Key);
        await Assert.That(region.Text).IsEqualTo(FirstCall);
        await Assert.That(AutomationProperties.GetLiveSetting(region)).IsEqualTo(AutomationLiveSetting.Off);
        view.ToolAnnouncements = ToolAnnouncementMode.Assertive;
        await Assert.That(AutomationProperties.GetLiveSetting(region)).IsEqualTo(AutomationLiveSetting.Assertive);
        var other = CreateThread();
        AddTool(other, other.Main.Key);
        view.DataContext = other;
        await Assert.That(region.Text).IsEqualTo(string.Empty);
        AddTool(thread, thread.Main.Key);
        await Assert.That(region.Text).IsEqualTo(string.Empty);
        AddTool(other, other.Main.Key);
        await Assert.That(region.Text).IsEqualTo(FirstCall);
        window.Close();
    });

    /// <summary>Existing steps, reasoning and expansion do not replay tool announcements.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SeedsExistingStepsAndAnnouncesOnlyNewTools()
    {
        var thread = CreateThread();
        AddTool(thread, thread.Main.Key);
        var announcements = new List<string>();
        using var tracker = new ToolAnnouncementTracker(thread, announcements.Add);
        var steps = (StepsItem)thread.Main.Items[^1];
        steps.IsExpanded = true;
        await Assert.That(announcements.Count).IsEqualTo(0);
        AddTool(thread, thread.Main.Key);
        thread.Main.Items.Add(new(ItemKind.Reasoning, "private reasoning"));
        thread.Main.Items.Add(new(ItemKind.Answer, "public output"));
        await Assert.That(announcements.Count).IsEqualTo(1);
        await Assert.That(announcements[0]).IsEqualTo(FirstCall);
    }

    /// <summary>New lanes announce without requiring selection of their transcript.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ObservesDelegatedLanesAndStopsAfterDisposal()
    {
        var thread = CreateThread();
        var announcements = new List<string>();
        using (var tracker = new ToolAnnouncementTracker(thread, announcements.Add))
        {
            var lane = new LaneKey(thread.TaskId, 1);
            thread.Apply(new(thread.HostId, FeedKind.Lane, lane, 0, null, new LaneInfo("secret title", "node", "host", "model", "secret prompt")));
            AddTool(thread, lane);
            await Assert.That(announcements[0]).IsEqualTo("Tool call 1 in sub-task.");
            var removed = thread.Lanes[^1];
            _ = thread.Lanes.Remove(removed);
            AddTool(thread, lane);
        }

        AddTool(thread, thread.Main.Key);
        await Assert.That(announcements.Count).IsEqualTo(1);
    }

    /// <summary>History and resubscription remain silent until fresh calls arrive.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DoesNotReplayHistoryOrReattachedTranscript()
    {
        var thread = CreateThread();
        var announcements = new List<string>();
        using (var tracker = new ToolAnnouncementTracker(thread, announcements.Add))
        {
            thread.IsHistory = true;
            AddTool(thread, thread.Main.Key);
            thread.IsHistory = false;
            thread.Main.Items.Clear();
            AddTool(thread, thread.Main.Key);
        }

        using var reattached = new ToolAnnouncementTracker(thread, announcements.Add);
        await Assert.That(announcements.Count).IsEqualTo(1);
        AddTool(thread, thread.Main.Key);
        await Assert.That(announcements.Count).IsEqualTo(Pair);
    }

    /// <summary>Native tools use safe labels while native text and names remain private.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ObservesNativeToolsWithoutAnnouncingChildContent()
    {
        var thread = CreateThread();
        var child = new NativeChildEvent("child", "Running") { Tool = "private tool", Text = "secret argument" };
        thread.Apply(new(thread.HostId, FeedKind.Activity, thread.Main.Key, 0, null, child.ToActivity()));
        var announcements = new List<string>();
        using var tracker = new ToolAnnouncementTracker(thread, announcements.Add);
        var update = child with { Tool = string.Empty, Text = "private child output", Name = "private child name" };
        thread.Apply(new(thread.HostId, FeedKind.Activity, thread.Main.Key, 0, null, update.ToActivity()));
        await Assert.That(announcements.Count).IsEqualTo(0);
        thread.Apply(new(thread.HostId, FeedKind.Activity, thread.Main.Key, 0, null, child.ToActivity()));
        await Assert.That(announcements[0]).IsEqualTo("Tool call 1 in native subagent.");
        thread.Main.NativeChildren.Clear();
        thread.Apply(new(thread.HostId, FeedKind.Activity, thread.Main.Key, 0, null, child.ToActivity()));
        await Assert.That(announcements.Count).IsEqualTo(Pair);
    }

    /// <summary>Creates a selected live conversation.</summary>
    /// <returns>The conversation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ThreadViewModel CreateThread() =>
        new(new(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Running, "request"), Guid.NewGuid(), static (_, _) => { }, new NoQueues());

    /// <summary>Appends tool activity containing details that must never be announced.</summary>
    /// <param name="thread">The conversation.</param>
    /// <param name="lane">The tool's lane.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void AddTool(ThreadViewModel thread, LaneKey lane) =>
        thread.Apply(new(thread.HostId, FeedKind.Activity, lane, 0, null, new RunActivity("private tool", "secret argument and path")));
}
