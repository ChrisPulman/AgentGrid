// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Preserves available cache telemetry without manufacturing missing counts.</summary>
internal sealed class CachedUsageTests
{
    /// <summary>The cumulative input count.</summary>
    private const long Input = 10;

    /// <summary>The cumulative output count.</summary>
    private const long Output = 2;

    /// <summary>The cumulative cache read count.</summary>
    private const long Cached = 3;

    /// <summary>The input count in an older replay.</summary>
    private const long OlderInput = 8;

    /// <summary>Old event payloads still decode and new payloads retain explicit zero.</summary>
    /// <param name="extended">Whether the optional field is encoded.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task ReadsLegacyAndExtendedUsage(bool extended)
    {
        using var payload = new FrameBuffer();
        payload.WriteGuid(Guid.NewGuid());
        payload.WriteVarint(1);
        payload.WriteVarint(0);
        payload.WriteInt64(Input);
        payload.WriteInt64(Output);
        if (extended)
        {
            payload.WriteBoolean(true);
            payload.WriteInt64(0);
        }

        var observer = new RecordingObserver();
        RunEventReader.Dispatch(MessageKind.RunUsage, payload.WrittenSpan, observer);
        await Assert.That(observer.Usage).IsEqualTo(new(Input, Output, extended ? 0 : null));
    }

    /// <summary>Turn totals keep unknown cache counts unknown after real input.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AddsCacheOnlyWhenAllTurnsReportIt()
    {
        var known = new RunUsage(Input, Output, Cached);
        await Assert.That(default(RunTotals).Add(known)).IsEqualTo(known);
        await Assert.That(new RunTotals(0, known).Add(known)).IsEqualTo(new(Input + Input, Output + Output, Cached + Cached));
        await Assert.That(new RunTotals(0, new(Input, Output)).Add(known).CachedInputTokens).IsNull();
    }

    /// <summary>Cumulative replay cannot lower the recorded cache count or lose model attribution.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RecordsCumulativeCacheAndModel()
    {
        var node = new NodeProfile(Guid.NewGuid(), "agent", "Agent", "model", string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
        var entries = new List<TaskUsageEntry>();
        var run = Guid.NewGuid();
        var now = DateTimeOffset.UnixEpoch;
        _ = TaskUsage.Record(entries, run, node, now, new(Input, Output, Cached));
        _ = TaskUsage.Record(entries, run, node, now, new(OlderInput, 1, Output));
        await Assert.That(entries[0].Usage).IsEqualTo(new RunUsage(Input, Output, Cached));
        await Assert.That(entries[0].Model).IsEqualTo(node.Model);
        _ = TaskUsage.Record(entries, Guid.NewGuid(), node, now, new(1, 1));
        await Assert.That(TaskUsage.Reported(entries)!.Value.CachedInputTokens).IsNull();
    }
}
