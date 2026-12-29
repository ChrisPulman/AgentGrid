// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace AgentGrid.Tests;

/// <summary>Rendered activity strip and wheel navigation.</summary>
[NotInParallel]
internal sealed class ActivityStripTests
{
    /// <summary>Legacy replay identifies a lane without inventing a worker identity.</summary>
    /// <returns>The replay checks.</returns>
    [Test]
    internal async Task LegacyActivityUsesAssignmentNumber()
    {
        var run = Guid.NewGuid();
        using var payload = new FrameBuffer();
        payload.WriteGuid(run);
        payload.WriteVarint(1);
        payload.WriteVarint(1);
        payload.WriteString("Package build");
        payload.WriteString("Claude");
        payload.WriteString("Studio");
        payload.WriteString("Opus");
        payload.WriteString("Produce artifacts");
        var observer = new RecordingObserver();
        RunEventReader.Dispatch(MessageKind.RunLane, payload.WrittenSpan, observer);
        var lane = new LaneViewModel(new(run, 1), observer.GetLane(run, 1)!);
        await Assert.That(lane.Badge).IsEqualTo("#1");
        await Assert.That(lane.Worker.Host).IsEqualTo(Guid.Empty);
        await Assert.That(lane.Place).IsEqualTo("Claude on Studio");
    }

    /// <summary>Wheel navigation moves the strip independently of the selected transcript.</summary>
    /// <returns>The rendered activity checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ActivityWheelKeepsSelection() => HeadlessApp.RunAsync(static async () =>
    {
        var host = Guid.NewGuid();
        var summary = new RunSummary(Guid.NewGuid(), true, host, 0, RunPhase.Running, "Prepare the next release") { Leader = "Claude on Studio" };
        var thread = new ThreadViewModel(summary, host, static (_, _) => { }, new NoQueues());
        string[] titles = ["Build installer", "Review changes", "Update docs", "Check tests", "Publish packages", "Verify release"];
        for (var index = 0; index < titles.Length; index++)
        {
            var key = new LaneKey(summary.RunId, index + 1);
            var info = new LaneInfo(titles[index], "Claude (C:/Tools)", "Studio", "Opus", "Check release") { WorkerLabel = $"n{index + 1}", AssignmentId = $"release-{index}" };
            thread.Apply(new(host, FeedKind.Lane, key, 0, null, info));
            thread.Apply(new(host, FeedKind.Phase, key, 0, null, new PhaseChange(RunPhase.Running)));
        }

        const int width = 780;
        const int height = 480;
        using var view = new ThreadView { DataContext = thread };
        var window = new Window { Content = view, Width = width, Height = height };
        try
        {
            window.Show();
            window.UpdateLayout();
            var toggle = view.FindControl<ToggleButton>("ShowUsage")!;
            var usage = view.FindDescendantOfType<TaskUsageView>()!;
            await Assert.That(usage.IsEffectivelyVisible).IsFalse();
            Click(window, toggle);
            await Assert.That(usage.IsEffectivelyVisible).IsTrue();
            Click(window, toggle);
            await Assert.That(usage.IsEffectivelyVisible).IsFalse();
            var cards = view.FindControl<ListBox>("TaskLanes")!;
            var scroll = cards.FindDescendantOfType<ScrollViewer>()!;
            await Assert.That(scroll.Extent.Width).IsGreaterThan(scroll.Viewport.Width);
            await Assert.That(thread.Lanes[1].Badge).IsNotEqualTo(thread.Lanes[^1].Badge);
            await Assert.That(thread.Lanes[1].Provider).IsEqualTo("Claude · Opus");
            await Pictures.SaveAsync(window, "activity-compact");
            var point = cards.TranslatePoint(new Rect(cards.Bounds.Size).Center, window)!.Value;
            window.MouseWheel(point, new(0, -1));
            window.UpdateLayout();
            await Assert.That(scroll.Offset.X).IsGreaterThan(0);
            await Assert.That(thread.SelectedLane).IsSameReferenceAs(thread.Main);
            window.MouseWheel(point, new(0, 1));
            window.UpdateLayout();
            await Assert.That(scroll.Offset.X).IsEqualTo(0);
            await Assert.That(thread.SelectedLane).IsSameReferenceAs(thread.Main);
            const int review = 2;
            Click(window, cards.ContainerFromIndex(review)!);
            await Assert.That(thread.SelectedLane).IsSameReferenceAs(thread.Lanes[review]);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Click a rendered control and apply its layout changes.</summary>
    /// <param name="window">The test window.</param>
    /// <param name="control">The click target.</param>
    private static void Click(Window window, Control control)
    {
        var point = control.TranslatePoint(new Rect(control.Bounds.Size).Center, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
    }
}
