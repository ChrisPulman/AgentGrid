// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the presentation of pause and resume states.</summary>
internal sealed class PauseViewModelTests
{
    /// <summary>Pause states remain active and visible while an approval is open.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PauseStatesRemainVisibleWithApproval()
    {
        var runId = Guid.NewGuid();
        var hostId = Guid.NewGuid();
        var summary = new RunSummary(runId, IsTask: true, Guid.NewGuid(), 0, RunPhase.Running, "go");
        var thread = new ThreadViewModel(summary, hostId, static (_, _) => { }, new NoQueues());
        var key = new LaneKey(runId, 0);
        var changed = new List<string?>();
        thread.PropertyChanged += (_, args) => changed.Add(args.PropertyName);
        thread.Apply(new(hostId, FeedKind.Approval, key, 1, null, new RunQuestion(new RunActivity("Run", "command"), [])));
        thread.Apply(new(hostId, FeedKind.Phase, key, 0, null, new PhaseChange(RunPhase.Pausing)));

        await Assert.That(thread.StateText).IsEqualTo("Pausing");
        await Assert.That(thread.IsActive).IsTrue();
        await Assert.That(thread.CanPause).IsFalse();
        await Assert.That(thread.CanResume).IsFalse();
        await Assert.That(thread.IsPausing).IsTrue();
        await Assert.That(changed.Contains(nameof(ThreadViewModel.CanPause))).IsTrue();
        await Assert.That(changed.Contains(nameof(ThreadViewModel.CanResume))).IsTrue();
        await Assert.That(changed.Contains(nameof(ThreadViewModel.IsPausing))).IsTrue();

        thread.Apply(new(hostId, FeedKind.Phase, key, 0, null, new PhaseChange(RunPhase.Paused)));
        await Assert.That(thread.StateText).IsEqualTo("Paused");
        await Assert.That(thread.IsActive).IsTrue();
        await Assert.That(thread.CanResume).IsTrue();
        await Assert.That(thread.IsPausing).IsFalse();
        await Assert.That(thread.Main.Group).IsEqualTo(LaneGroup.Waiting);

        thread.Apply(new(hostId, FeedKind.Phase, key, 0, null, new PhaseChange(RunPhase.Running)));
        await Assert.That(thread.StateText).IsEqualTo("Needs you");
        await Assert.That(thread.CanPause).IsTrue();
        await Assert.That(thread.CanResume).IsFalse();
    }

    /// <summary>A disk-space hold retains its own pause indication.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DiskSpaceHoldRemainsDistinct()
    {
        var runId = Guid.NewGuid();
        var hostId = Guid.NewGuid();
        var thread = new ThreadViewModel(new(runId, true, Guid.NewGuid(), 0, RunPhase.Queued, "go"), hostId, static (_, _) => { }, new NoQueues());
        thread.Apply(new(hostId, FeedKind.Phase, new(runId, 0), 0, null, new PhaseChange(RunPhase.Queued, RunFailure.DiskFull, "Free space")));

        await Assert.That(thread.Main.IsPaused).IsTrue();
        await Assert.That(thread.StateText).IsEqualTo("Paused: Free space");
        await Assert.That(thread.CanResume).IsFalse();
        await Assert.That(thread.IsActive).IsTrue();
    }
}
