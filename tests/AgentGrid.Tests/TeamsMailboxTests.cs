// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Teams;
using AgentGrid.TeamsRelay;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Ensures relay delivery, deduplication and reply routes belong to one connected Master.</summary>
internal sealed class TeamsMailboxTests
{
    /// <summary>Verified Teams activity.</summary>
    private readonly TeamsInbound _message = new("id", Guid.NewGuid(), Guid.NewGuid(), "conversation", string.Empty, false, "status");

    /// <summary>Personal conversation reply destination.</summary>
    private readonly TeamsAddress _address = new("https://smba.trafficmanager.net/emea/", "conversation", "id", "bot");

    /// <summary>Only one Master can consume an activity or address replies.</summary>
    /// <returns>Lease and replay assertions.</returns>
    [Test]
    internal async Task DeliveryIsExclusiveAndDisconnectRevokesRoutes()
    {
        var mailbox = new TeamsMailbox(new ManualTime());
        var owner = Guid.NewGuid();
        var other = Guid.NewGuid();
        await Assert.That(mailbox.TryPost(_message, _address)).IsFalse();
        await Assert.That(mailbox.Poll(owner, out _)).IsTrue();
        await Assert.That(mailbox.TryPost(_message, _address)).IsTrue();
        await Assert.That(mailbox.TryPost(_message, _address)).IsTrue();
        await Assert.That(mailbox.Poll(other, out _)).IsFalse();
        await Assert.That(mailbox.Poll(owner, out var delivery)).IsTrue();
        await Assert.That(delivery!.Message).IsEqualTo(_message);
        await Assert.That(mailbox.Find(other, delivery.Route)).IsNull();
        await Assert.That(mailbox.Find(owner, delivery.Route)).IsEqualTo(_address);
        await Assert.That(mailbox.Poll(owner, out var repeated)).IsTrue();
        await Assert.That(repeated).IsNull();
        mailbox.Disconnect(owner);
        await Assert.That(mailbox.Poll(other, out _)).IsTrue();
        await Assert.That(mailbox.Find(other, delivery.Route)).IsNull();
        await Assert.That(mailbox.TryPost(_message, _address)).IsTrue();
        await Assert.That(mailbox.Poll(other, out var replay)).IsTrue();
        await Assert.That(replay).IsNull();
    }

    /// <summary>Expired queued commands cannot reach a replacement session.</summary>
    /// <returns>Expiry assertions.</returns>
    [Test]
    internal async Task StaleWorkDoesNotCrossSessions()
    {
        var clock = new ManualTime();
        var mailbox = new TeamsMailbox(clock);
        var owner = Guid.NewGuid();
        await Assert.That(mailbox.Poll(owner, out _)).IsTrue();
        await Assert.That(mailbox.TryPost(_message, _address)).IsTrue();
        clock.Advance(TimeSpan.FromMinutes(1));
        await Assert.That(mailbox.TryPost(_message with { Id = "later" }, _address)).IsFalse();
        await Assert.That(mailbox.Poll(Guid.NewGuid(), out var result)).IsTrue();
        await Assert.That(result).IsNull();
        await Assert.That(mailbox.Poll(owner, out _)).IsFalse();
    }
}
