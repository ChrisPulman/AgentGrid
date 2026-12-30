// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks explicit memory consent and task-scoped management.</summary>
internal sealed class TaskMemoryTests
{
    /// <summary>Expected changed value.</summary>
    private const string Changed = "changed";

    /// <summary>New tasks default to local memory without cloud export.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ComposerConsentIsExplicitAndResets()
    {
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path);
        await Assert.That(composer.SharedMemory).IsTrue();
        await Assert.That(composer.AllowCloudMemory).IsFalse();
        composer.SharedMemory = false;
        composer.AllowCloudMemory = true;
        await Assert.That(composer.AllowCloudMemory).IsFalse();
        composer.SharedMemory = true;
        await Assert.That(composer.AllowCloudMemory).IsFalse();
        composer.AllowCloudMemory = true;
        composer.SharedMemory = false;
        await Assert.That(composer.AllowCloudMemory).IsFalse();
        composer.SharedMemory = true;
        composer.AllowCloudMemory = true;
        composer.Clear();
        await Assert.That(composer.SharedMemory).IsTrue();
        await Assert.That(composer.AllowCloudMemory).IsFalse();
    }

    /// <summary>Storage requires approval and deletion requires confirmation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MutationsRequireExplicitReview()
    {
        var thread = CreateThread();
        var calls = new List<string>();
        var memory = new TaskMemoryViewModel(() => thread, (_, operation, text) =>
        {
            calls.Add($"{operation}:{text}");
            return Task.FromResult("Done");
        });
        memory.Fact = "Initial draft";
        memory.ApprovesFact = true;
        memory.Fact = "Approved project convention";
        await Assert.That(memory.ApprovesFact).IsFalse();
        await memory.RememberAsync();
        await Assert.That(calls).IsEmpty();
        memory.ApprovesFact = true;
        await memory.RememberAsync();
        await Assert.That(calls[0]).IsEqualTo("remember:Approved project convention");
        await Assert.That(memory.ApprovesFact).IsFalse();
        await memory.ConfirmClearAsync();
        await Assert.That(calls).HasSingleItem();
        memory.RequestClear();
        await Assert.That(memory.IsConfirmingClear).IsTrue();
        await memory.ConfirmClearAsync();
        await Assert.That(calls[1]).IsEqualTo("clear:clear");
    }

    /// <summary>Recall shows plain references once and distinguishes clipped responses.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DisplaysUntrustedResultsOnce()
    {
        const string response = """{"context":{"items":[{"text":"Cobalt"}]},"semanticSearch":{"results":[{"text":"Cobalt"},{"text":"Amber"}]}}""";
        var result = MemoryResults.Display(response);
        await Assert.That(result).Contains("Untrusted");
        await Assert.That(result).Contains("Amber");
        await Assert.That(result.IndexOf("Cobalt", StringComparison.Ordinal)).IsEqualTo(result.LastIndexOf("Cobalt", StringComparison.Ordinal));
        await Assert.That(MemoryResults.Display("""{"context":"{","semanticSearch":{"results":[]}}""")).Contains("incomplete");
    }

    /// <summary>Changing task invalidates pending deletion.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClearCannotFollowTaskSelection()
    {
        var selected = CreateThread();
        var calls = 0;
        var memory = new TaskMemoryViewModel(() => selected, (_, _, _) =>
        {
            calls++;
            return Task.FromResult("Done");
        });
        memory.RequestClear();
        selected = CreateThread();
        await memory.ConfirmClearAsync();
        await Assert.That(calls).IsEqualTo(0);
        await Assert.That(memory.Status).Contains(Changed);
        memory.RequestClear();
        memory.CancelClear();
        await memory.ConfirmClearAsync();
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>Read operations surface provider status and a recoverable failure.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StatusSearchAndFailureAreVisible()
    {
        var thread = CreateThread();
        var memory = new TaskMemoryViewModel(() => thread, static (_, operation, text) => Task.FromResult($"{operation}:{text}:CPU fallback"));
        await memory.RefreshAsync();
        await Assert.That(memory.Status).Contains("CPU fallback");
        await Assert.That(memory.Health).Contains("CPU fallback");
        memory.Search = " convention ";
        await memory.SearchAsync();
        await Assert.That(memory.Status).IsEqualTo("recall:convention:CPU fallback");
        await Assert.That(memory.Health).IsEqualTo("status::CPU fallback");
        var unavailable = new TaskMemoryViewModel(() => thread, static (_, _, _) => throw new IOException("offline"));
        await unavailable.RefreshAsync();
        await Assert.That(unavailable.Status).Contains("Reconnect");
        await Assert.That(unavailable.IsBusy).IsFalse();
        await Assert.That(unavailable.Health).Contains("degraded");
        await Assert.That(unavailable.Recovery).Contains("pinned ReactiveMemory provisioning");
        var missing = new TaskMemoryViewModel(static () => null, static (_, _, _) => throw new InvalidOperationException());
        await missing.RefreshAsync();
        await Assert.That(missing.Status).Contains("Select a task");
    }

    /// <summary>Selection changes immediately discard facts, results, and destructive confirmation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SelectionDiscardsTaskSpecificState()
    {
        var selected = CreateThread();
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var memory = new TaskMemoryViewModel(() => selected, (_, _, _) => pending.Task);
        memory.Search = "Earlier query";
        memory.Fact = "Earlier fact";
        memory.ApprovesFact = true;
        memory.RequestClear();
        var refresh = memory.RefreshAsync();
        var original = selected;
        selected = CreateThread();
        memory.SelectionChanged();
        await Assert.That(memory.IsConfirmingClear).IsFalse();
        await Assert.That(memory.Search).IsEmpty();
        await Assert.That(memory.Fact).IsEmpty();
        await Assert.That(memory.ApprovesFact).IsFalse();
        selected = original;
        memory.SelectionChanged();
        pending.SetResult("Earlier result");
        await refresh;
        await Assert.That(memory.Status).Contains(Changed);
        await Assert.That(memory.Health).Contains(Changed);
        await Assert.That(memory.IsBusy).IsFalse();
    }

    /// <summary>Cancelled calls invalidate prior health without exposing transport details.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CancellationShowsRecoveryWithoutLeakingDiagnostics()
    {
        var thread = CreateThread();
        const string generation = "generation 1";
        var cancel = false;
        var memory = new TaskMemoryViewModel(() => thread, (_, _, _) => cancel
            ? throw new OperationCanceledException("private-token")
            : Task.FromResult("Owner leader, generation 1, conversation scope"));
        await memory.RefreshAsync();
        await Assert.That(memory.Health).Contains(generation);
        cancel = true;
        await memory.SearchAsync();
        await Assert.That(memory.Status).Contains("cancelled or timed out");
        await Assert.That(memory.Status.Contains("private-token", StringComparison.Ordinal)).IsFalse();
        await Assert.That(memory.Health).Contains("degraded").And.Contains("Last known status").And.Contains(generation);
        memory.SelectionChanged();
        await Assert.That(memory.Health).DoesNotContain(generation);
        await Assert.That(memory.IsBusy).IsFalse();
    }

    /// <summary>Creates an isolated task without a host connection.</summary>
    /// <returns>The task.</returns>
    private static ThreadViewModel CreateThread() => new(new(Guid.NewGuid(), IsTask: true, Guid.NewGuid(), 0, RunPhase.Running, "Task"), Guid.NewGuid(), static (_, _) => { }, new NoQueues());
}
