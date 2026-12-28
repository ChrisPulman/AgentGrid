// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks ownership and restart semantics independently of provider behavior.</summary>
internal sealed class BotGuardTests
{
    /// <summary>One authenticated owner.</summary>
    private const string Owner = "owner-master";

    /// <summary>Another authenticated Master.</summary>
    private const string Other = "other-master";

    /// <summary>Bot ownership survives checkpoint serialization through a separate private owner record.</summary>
    /// <returns>The retained owner checks.</returns>
    [Test]
    internal async Task OwnerBindingSurvivesRestart()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        _ = store.LoadTasks();
        var state = State();
        store.SaveTaskMaster(state.Request.TaskId, Owner);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState);
        await Assert.That(System.Text.Encoding.UTF8.GetString(bytes)).DoesNotContain(Owner);
        var restored = JsonSerializer.Deserialize(bytes, EngineJsonContext.Default.TaskState)!;
        await Assert.That(BotGuard.Allows(restored, Owner)).IsFalse();
        restored.MemoryMaster = store.LoadTaskMaster(restored.Request.TaskId);
        await Assert.That(BotGuard.Allows(restored, Owner)).IsTrue();
        await Assert.That(BotGuard.Allows(restored, Other)).IsFalse();
        await Assert.That(BotGuard.Allows(restored, string.Empty)).IsFalse();
    }

    /// <summary>Restored bot work stops and cannot automatically follow an older queue.</summary>
    /// <returns>The terminal state checks.</returns>
    [Test]
    internal async Task InterruptedBotStopsWithoutFollowingQueue()
    {
        var state = State();
        state.SetQueue([new(state.Request.TaskId, "Follow up")]);
        await Assert.That(BotGuard.Recover(state)).IsTrue();
        await Assert.That(state.IsFinished).IsTrue();
        await Assert.That(state.End.Phase).IsEqualTo(RunPhase.Cancelled);
        await Assert.That(state.End.Message).Contains("restart");
        await Assert.That(state.Queue).IsEmpty();
        await Assert.That(state.CreateNext()).IsNull();
    }

    /// <summary>Finished outcomes remain available for the bot run history.</summary>
    /// <returns>The preserved outcome checks.</returns>
    [Test]
    internal async Task FinishedBotKeepsItsOutcome()
    {
        var state = State();
        state.IsFinished = true;
        state.End = new(RunPhase.Completed, RunFailure.None, "Finished");
        state.Result = "Report available";
        await Assert.That(BotGuard.Recover(state)).IsTrue();
        await Assert.That(state.End.Phase).IsEqualTo(RunPhase.Completed);
        await Assert.That(state.Result).IsEqualTo("Report available");
    }

    /// <summary>Ordinary task recovery keeps its existing behavior.</summary>
    /// <returns>The non-bot checks.</returns>
    [Test]
    internal async Task OrdinaryTasksKeepExistingRecovery()
    {
        var state = State();
        state.Request = state.Request with { BotId = Guid.Empty };
        await Assert.That(BotGuard.Allows(state, Other)).IsTrue();
        await Assert.That(BotGuard.Recover(state)).IsFalse();
        await Assert.That(state.IsFinished).IsFalse();
    }

    /// <summary>The real orchestrator restores ownership and terminal state before announcing a bot.</summary>
    /// <returns>The restart and access checks.</returns>
    [Test]
    internal async Task OrchestratorRestoresBotWithoutRelaunching()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var self = new NodeIdentity(Guid.NewGuid(), "Host", string.Empty, string.Empty, []);
        var state = State();
        state.Request = state.Request with
        {
            Orchestrators = [new(self.Id, "test", "Agent", string.Empty, string.Empty, PermissionLevel.ReadOnly, folder.Path, string.Empty)],
        };
        _ = store.LoadTasks();
        store.SaveTaskMaster(state.Request.TaskId, Owner);
        store.SaveTask(state.Request.TaskId, JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState));
        var time = new ManualTime();
        await using var service = new OrchestratorService(
            self,
            static () => new([], 0, string.Empty, string.Empty),
            new(store),
            store,
            new(store),
            new(store.FilesPath, time),
            time);
        using var stop = new CancellationTokenSource();
        var work = service.RunAsync(stop.Token);
        await Assert.That(service.Snapshot(Owner)).HasSingleItem();
        await Assert.That(service.Snapshot(Other)).IsEmpty();
        await Assert.That(service.Snapshot()).IsEmpty();
        await Assert.That(service.AllowsTask(state.Request.TaskId, Owner)).IsTrue();
        await Assert.That(service.AllowsTask(state.Request.TaskId, Other)).IsFalse();
        await Assert.That(service.BotMaster(state.Request.TaskId)).IsEqualTo(Owner);
        await Assert.That(service.BotMaster(Guid.NewGuid())).IsEmpty();
        await Assert.That(service.Find(state.Request.TaskId)!.State.End.Phase).IsEqualTo(RunPhase.Cancelled);
        await Assert.That(() => service.Start(state.Request with { BotId = Guid.Empty }, null, Other)).Throws<InvalidOperationException>();
        service.Forget(state.Request.TaskId);
        await Assert.That(service.AllowsTask(state.Request.TaskId, Other)).IsFalse();
        await stop.CancelAsync();
        await Assert.That(async () => await work).Throws<OperationCanceledException>();
    }

    /// <summary>Creates an unfinished local bot task.</summary>
    /// <returns>The task to recover.</returns>
    private static TaskState State() => new() { Request = new(Guid.NewGuid(), "Run report", [], [], string.Empty, string.Empty) { BotId = Guid.NewGuid() }, MemoryMaster = Owner };
}
