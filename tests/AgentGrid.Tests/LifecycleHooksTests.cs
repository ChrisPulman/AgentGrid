// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Tests;

/// <summary>Checks local lifecycle delivery and its trust boundary.</summary>
internal sealed class LifecycleHooksTests
{
    /// <summary>The default recipient journal.</summary>
    private const string JournalName = "lifecycle-events.log";

    /// <summary>The number of distinct sample lifecycle events.</summary>
    private const int EventCount = 3;

    /// <summary>Real task phases publish redacted, versioned events and retries survive restart.</summary>
    /// <returns>The test work.</returns>
    [Test]
    internal async Task PublishesAndDeduplicatesAcrossRestart()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        try
        {
            var id = Guid.NewGuid();
            var hooks = new LifecycleHooks(folder, TimeSpan.FromSeconds(1));
            var questionId = 0;
            using (var log = new RunLog(id, hooks))
            {
                log.SetPhase(0, new(RunPhase.Starting, RunFailure.None, "secret prompt"));
                log.SetPhase(0, new(RunPhase.Starting));
                _ = log.AskAsync(1, new(new("private title", "private arguments"), []), out questionId);
                hooks.Publish(id, "approval", 1, questionId);
                log.SetPhase(0, new(RunPhase.Completed));
            }

            await hooks.DrainAsync();
            var restarted = new LifecycleHooks(folder, TimeSpan.FromSeconds(1));
            restarted.Publish(id, "start");
            await restarted.DrainAsync();
            var lines = await File.ReadAllLinesAsync(Path.Combine(folder, JournalName));
            await Assert.That(lines).IsEquivalentTo([$"v1|{id:D}|start|0|0", $"v1|{id:D}|approval|1|{questionId}", $"v1|{id:D}|completion|0|0"]);
            await Assert.That(hooks.Audit.Length).IsEqualTo(EventCount);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Handler failures do not replace task results and can be retried.</summary>
    /// <returns>The test work.</returns>
    [Test]
    internal async Task RecordsFailureAndAllowsRecovery()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        try
        {
            var hooks = new LifecycleHooks(folder, TimeSpan.FromSeconds(1));
            var journal = Path.Combine(folder, JournalName);
            _ = Directory.CreateDirectory(journal);
            var id = Guid.NewGuid();
            using var log = new RunLog(id, hooks);
            log.SetPhase(0, new(RunPhase.Failed, RunFailure.Agent, "private failure"));
            await hooks.DrainAsync();
            await Assert.That(log.Phase).IsEqualTo(RunPhase.Failed);
            await Assert.That(hooks.Audit[0]).IsEqualTo($"v1|{id:D}|failure|0|0|failed");
            var audit = await File.ReadAllLinesAsync(Path.Combine(folder, "lifecycle-events.audit.log"));
            await Assert.That(audit).IsEquivalentTo([$"v1|{id:D}|failure|0|0|failed"]);
            Directory.Delete(journal);
            hooks.Publish(id, "failure");
            await hooks.DrainAsync();
            var recovered = await File.ReadAllLinesAsync(journal);
            await Assert.That(recovered.Length).IsEqualTo(1);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The owner-selected recipient receives events without granting a task capability.</summary>
    /// <returns>The test work.</returns>
    [Test]
    internal async Task DeliversToOwnerConfiguredRecipient()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        try
        {
            const string Configuration = "{\"enabled\":true,\"handler\":\"journal\",\"recipient\":\"notifications\",\"timeoutMilliseconds\":1000}";
            await File.WriteAllTextAsync(Path.Combine(folder, "lifecycle-hooks.json"), Configuration);
            var hooks = LifecycleHooks.Load(folder);
            await Assert.That(hooks).IsNotNull();
            var id = Guid.NewGuid();
            hooks!.Publish(id, "completion");
            await hooks.DrainAsync();
            var lines = await File.ReadAllLinesAsync(Path.Combine(folder, "lifecycle-notifications.log"));
            await Assert.That(lines).IsEquivalentTo([$"v1|{id:D}|completion|0|0"]);
            await Assert.That(File.Exists(Path.Combine(folder, JournalName))).IsFalse();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Only explicit local journal configuration enables delivery.</summary>
    /// <returns>The test work.</returns>
    [Test]
    internal async Task RejectsCommandsAndInvalidConfiguration()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        try
        {
            await Assert.That(LifecycleHooks.Load(folder)).IsNull();
            var path = Path.Combine(folder, "lifecycle-hooks.json");
            await File.WriteAllTextAsync(path, "{\"enabled\":true,\"handler\":\"command\",\"timeoutMilliseconds\":1000}");
            await Assert.That(LifecycleHooks.Load(folder)).IsNull();
            await File.WriteAllTextAsync(path, "{\"enabled\":true,\"handler\":\"journal\",\"timeoutMilliseconds\":0}");
            await Assert.That(LifecycleHooks.Load(folder)).IsNull();
            await File.WriteAllTextAsync(path, "{\"enabled\":true,\"handler\":\"journal\",\"timeoutMilliseconds\":1000}");
            await Assert.That(LifecycleHooks.Load(folder)).IsNotNull();
            await File.WriteAllTextAsync(path, "{\"enabled\":true,\"handler\":\"journal\",\"recipient\":\"../escape\",\"timeoutMilliseconds\":1000}");
            await Assert.That(LifecycleHooks.Load(folder)).IsNull();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
