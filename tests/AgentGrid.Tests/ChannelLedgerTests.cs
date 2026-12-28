// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Connectors;
using AgentGrid.Core.Security;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies private deduplication across independent Master sessions.</summary>
internal sealed class ChannelLedgerTests
{
    /// <summary>Only one session can reserve a shared thread or a reviewed delivery.</summary>
    /// <returns>Persistence and scope checks.</returns>
    [Test]
    internal async Task KeepsThreadAndDeliveryClaims()
    {
        using var folder = new TestFolder();
        var first = new ChannelLedger(folder.Path);
        var second = new ChannelLedger(folder.Path);
        var account = new ChannelSource(ChannelKind.Discord, "100", "200", Secrets.CreateToken());
        var refreshed = account with { Credential = Secrets.CreateToken() };
        var message = new ChannelPost("3", "1", account.Sender, "private request");
        var next = message with { EventId = "4" };
        var id = Guid.NewGuid();
        const string reply = "Reviewed";
        await Assert.That(first.Link(account, message, id)).IsTrue();
        await Assert.That(second.Link(refreshed, next, Guid.NewGuid())).IsFalse();
        await Assert.That(second.Find(refreshed, next)).IsEqualTo(id);
        await Assert.That(first.Reserve(account, message, reply)).IsTrue();
        await Assert.That(second.Reserve(refreshed, next, reply)).IsFalse();
        await Assert.That(second.Reserve(refreshed, next, "Completed")).IsTrue();
        await Assert.That(first.Find(account with { Sender = "201" }, message)).IsEqualTo(Guid.Empty);
        await Assert.That(first.Find(account with { Target = "101" }, message)).IsEqualTo(Guid.Empty);
        await Assert.That(first.Find(account with { Kind = ChannelKind.Slack }, message)).IsEqualTo(Guid.Empty);
        await Assert.That(account.ToString()).DoesNotContain(account.Credential);
    }

    /// <summary>Each row and revision is a distinct Sheets review.</summary>
    /// <returns>Scope checks.</returns>
    [Test]
    internal async Task SeparatesSheetRows()
    {
        using var folder = new TestFolder();
        var ledger = new ChannelLedger(folder.Path);
        var source = new ChannelSource(ChannelKind.Google, "sheet", "Tasks!C:C", Secrets.CreateToken());
        var row = new ChannelPost("row-1-A", source.Target, source.Sender, "First");
        await Assert.That(ledger.Link(source, row, Guid.NewGuid())).IsTrue();
        await Assert.That(ledger.Find(source, row with { EventId = "row-2-A" })).IsEqualTo(Guid.Empty);
        await Assert.That(ledger.Find(source, row with { EventId = "row-1-B" })).IsEqualTo(Guid.Empty);
    }
}
