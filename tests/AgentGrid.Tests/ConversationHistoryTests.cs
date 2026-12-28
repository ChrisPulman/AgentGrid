// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests durable local conversations independently of host availability.</summary>
internal sealed class ConversationHistoryTests
{
    /// <summary>Lost tasks cannot leave workers showing live activity when the conversation is restored.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LostTaskRetiresOnlyUnfinishedWorkers()
    {
        var host = Guid.NewGuid();
        var run = Summary("Check worker states");
        var thread = new ThreadViewModel(run, host, static (_, _) => { }, new NoQueues());
        var running = new LaneKey(run.RunId, 1);
        const int secondWorker = 2;
        var done = new LaneKey(run.RunId, secondWorker);
        var info = new LaneInfo("Review", "Claude", "Server", string.Empty, "Check the change");
        thread.Apply(new(host, FeedKind.Lane, running, 0, null, info));
        thread.Apply(new(host, FeedKind.Phase, running, 0, null, new PhaseChange(RunPhase.Running)));
        thread.Apply(new(host, FeedKind.Lane, done, 0, null, info));
        thread.Apply(new(host, FeedKind.Phase, done, 0, null, new PhaseChange(RunPhase.Completed)));
        thread.Apply(new(host, FeedKind.Phase, new(run.RunId, 0), 0, null, new PhaseChange(RunPhase.Failed, RunFailure.Unreachable, "Task lost")));
        await Assert.That(Array.Find([.. thread.Lanes], lane => lane.Key == running)!.Phase).IsEqualTo(RunPhase.Failed);
        var restored = ThreadViewModel.Restore(thread.Capture(), static (_, _) => { }, new NoQueues())!;
        await Assert.That(Array.Find([.. restored.Lanes], lane => lane.Key == running)!.Phase).IsEqualTo(RunPhase.Failed);
        await Assert.That(Array.Find([.. restored.Lanes], lane => lane.Key == done)!.Phase).IsEqualTo(RunPhase.Completed);
    }

    /// <summary>Earlier requests, worker lanes and the applied cursor survive a file round trip.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RetainsFollowUpsAndWorkerLanes()
    {
        const uint LaneSequence = 2;
        const uint WorkerSequence = 3;
        const uint LatestSequence = 8;
        const int Both = 2;
        using var folder = new TestFolder();
        var store = new MasterStore(folder.Path);
        var host = Guid.NewGuid();
        var first = Summary("first");
        var thread = new ThreadViewModel(first, host, static (_, _) => { }, new NoQueues());
        var worker = new LaneKey(first.RunId, 1);
        thread.Apply(new(host, FeedKind.Answer, new(first.RunId, 0), 0, new("first answer"), null) { Sequence = 1 });
        var info = new LaneInfo("worker", "node", "host", "model", "work") { WorkerLabel = "n2", AssignmentId = "review" };
        thread.Apply(new(host, FeedKind.Lane, worker, 0, null, info) { Sequence = LaneSequence });
        thread.Apply(new(host, FeedKind.Answer, worker, 0, new("worker answer"), null) { Sequence = WorkerSequence });
        var next = Summary("follow up");
        thread.Begin(next, host);
        thread.LogId = next.LogId;
        thread.Apply(new(host, FeedKind.Answer, new(next.RunId, 0), 0, new("latest answer"), null) { Sequence = LatestSequence });
        store.Save(new() { Conversations = [thread.Capture()] });
        var restored = ThreadViewModel.Restore(store.Load().Conversations[0], static (_, _) => { }, new NoQueues())!;
        await Assert.That(restored.TaskIds.Count).IsEqualTo(Both);
        await Assert.That(restored.Lanes.Count).IsEqualTo(Both);
        await Assert.That(Flatten(restored.Main)).Contains("first answer");
        await Assert.That(Flatten(restored.Main)).Contains("latest answer");
        await Assert.That(restored.Lanes[1].Badge).IsEqualTo("n2");
        await Assert.That(restored.Lanes[1].Assignment).Contains("review");
        await Assert.That(Flatten(restored.Lanes[1])).Contains("worker answer");
        await Assert.That(restored.GetLastSequence()).IsEqualTo(LatestSequence);
        await Assert.That(restored.MustRestart(next, host)).IsFalse();
    }

    /// <summary>A restarted host cannot erase locally retained output or worker messages.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HostRestartPreservesOutput()
    {
        var host = Guid.NewGuid();
        const uint EarlierSequence = 12;
        var run = Summary("request");
        var thread = new ThreadViewModel(run, host, static (_, _) => { }, new NoQueues()) { LogId = run.LogId };
        thread.Apply(new(host, FeedKind.Answer, new(run.RunId, 0), 0, new("retained text"), null) { Sequence = EarlierSequence });
        var changed = run with { LogId = Guid.NewGuid() };
        await Assert.That(thread.MustRestart(changed, host)).IsTrue();
        thread.Restart(changed, host);
        thread.Apply(new(host, FeedKind.Answer, new(run.RunId, 0), 0, new("restarted result"), null) { Sequence = 1 });
        var restored = ThreadViewModel.Restore(thread.Capture(), static (_, _) => { }, new NoQueues())!;
        await Assert.That(Flatten(restored.Main)).Contains("retained text");
        await Assert.That(Flatten(restored.Main)).Contains("restarted result");
        var prompts = 0;
        foreach (var item in restored.Main.Items)
        {
            if (item.IsPrompt)
            {
                prompts++;
            }
        }

        await Assert.That(prompts).IsEqualTo(1);
        await Assert.That(restored.GetLastSequence()).IsEqualTo(1U);
    }

    /// <summary>Mutable inbox buffers cannot alter a retained event.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CopiesTextAndCursor()
    {
        const uint AppliedSequence = 42;
        var text = new StringBuilder("retained");
        var entry = SavedConversationEntry.From(new(Guid.NewGuid(), FeedKind.Answer, new(Guid.NewGuid(), 0), 0, text, null) { Sequence = AppliedSequence });
        _ = text.Append(" changed");
        await Assert.That(entry.CreateEvent().Text!.ToString()).IsEqualTo("retained");
        await Assert.That(entry.CreateEvent().Sequence).IsEqualTo(AppliedSequence);
    }

    /// <summary>Paused state and deletion cleanup survive a settings round trip.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RetainsPauseAndCleansDeletedQueue()
    {
        using var folder = new TestFolder();
        var store = new MasterStore(folder.Path);
        var host = Guid.NewGuid();
        const uint PausedSequence = 9;
        var run = Summary("paused request");
        var thread = new ThreadViewModel(run, host, static (_, _) => { }, new NoQueues());
        thread.Queue.IsReleased = true;
        thread.Apply(new(host, FeedKind.Phase, new(run.RunId, 0), 0, null, new PhaseChange(RunPhase.Paused)) { Sequence = PausedSequence });
        var settings = new MasterSettings { Conversations = [thread.Capture()], Queue = [new(run.RunId, "queued request")] };
        store.Save(settings);
        var restored = ThreadViewModel.Restore(store.Load().Conversations[0], static (_, _) => { }, new NoQueues())!;
        await Assert.That(restored.CanResume).IsTrue();
        await Assert.That(restored.Queue.IsReleased).IsTrue();
        store.Save(TaskRecords.Delete(settings, [run.RunId]));
        var deleted = store.Load();
        await Assert.That(deleted.Conversations.Length).IsEqualTo(0);
        await Assert.That(deleted.Queue.Length).IsEqualTo(0);
        await Assert.That(TaskRecords.IsDeleted(deleted, run.RunId)).IsTrue();
    }

    /// <summary>Creates a task description.</summary>
    /// <param name="prompt">The request.</param>
    /// <returns>The task description.</returns>
    private static RunSummary Summary(string prompt) => new(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Running, prompt);

    /// <summary>Reads rendered text.</summary>
    /// <param name="lane">The lane.</param>
    /// <returns>Its text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Flatten(LaneViewModel lane)
    {
        var text = new StringBuilder();
        foreach (var item in lane.Items)
        {
            _ = text.Append(item.Text).Append(' ');
        }

        return text.ToString();
    }
}
