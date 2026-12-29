// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Mobile;
using AgentGrid.Mobile.Client;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Native notification registration is scoped to the pairing that requested it.</summary>
internal sealed class MobileRegistrationTests
{
    /// <summary>Size of a phone storage key.</summary>
    private const int KeyLength = 32;

    /// <summary>The first test phone.</summary>
    private const string First = "123456789ABC";

    /// <summary>The replacement phone.</summary>
    private const string Second = "ABCDEF012345";

    /// <summary>Consent survives reopening, but never follows a new pairing.</summary>
    /// <returns>The consent checks.</returns>
    [Test]
    internal async Task ConsentFollowsPairing()
    {
        using var folder = new TestFolder();
        var key = new byte[KeyLength];
        using (var session = new MobileSession(folder.Path, key, PairAsync, static (_, _, _) => Task.FromResult(new MobileReply())))
        {
            await session.PairAsync(First, "Phone", default);
            await Assert.That(session.AlertDevice).IsEmpty();
            await Assert.That(session.ConfirmAlerts(First)).IsTrue();
        }

        using var reopened = new MobileSession(folder.Path, key, PairAsync, static (_, _, _) => Task.FromResult(new MobileReply { Error = "private diagnostic" }));
        await Assert.That(reopened.AlertDevice).IsEqualTo(First);
        var refusal = await reopened.SendAsync(new("push"), default, First);
        await Assert.That(refusal.Error).Contains("Master declined").And.DoesNotContain("private diagnostic");
        await reopened.PairAsync(Second, "Tablet", default);
        await Assert.That(reopened.ConfirmAlerts(First)).IsFalse();
        await Assert.That(reopened.AlertDevice).IsEmpty();
        await Assert.That(reopened.ConfirmAlerts(Second)).IsTrue();
        reopened.Forget();
        await Assert.That(reopened.AlertDevice).IsEqualTo(First);
        await Assert.That(reopened.ConfirmAlerts(Second)).IsFalse();
        reopened.Forget();
        await Assert.That(reopened.AlertDevice).IsEmpty();
    }

    /// <summary>An operation waiting behind a live request cannot transfer a token to a new Master.</summary>
    /// <returns>The queued registration checks.</returns>
    [Test]
    internal async Task PendingRegistrationCannotCrossPairings()
    {
        using var folder = new TestFolder();
        var pending = new TaskCompletionSource<MobileReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sends = 0;
        using var session = new MobileSession(
            folder.Path,
            new byte[KeyLength],
            PairAsync,
            (_, _, _) =>
            {
                _ = Interlocked.Increment(ref sends);
                return pending.Task;
            });
        await session.PairAsync(First, "Phone", default);
        await Assert.That(session.ConfirmAlerts(First)).IsTrue();
        var active = session.SendAsync(new("list"), default);
        var delayed = session.SendAsync(new("push"), default, session.AlertDevice);
        await session.PairAsync(Second, "Tablet", default);
        await Assert.That(session.ConfirmAlerts(Second)).IsTrue();
        pending.SetResult(new());
        await Assert.That(async () => await active).Throws<OperationCanceledException>();
        await Assert.That(async () => await delayed).Throws<OperationCanceledException>();
        await Assert.That(sends).IsEqualTo(1);
    }

    /// <summary>Returns an isolated pairing for each test ticket.</summary>
    /// <param name="ticket">Synthetic device identifier.</param>
    /// <param name="name">Display name.</param>
    /// <param name="token">Caller lifetime.</param>
    /// <returns>The synthetic endpoint.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<MobileEndpoint> PairAsync(string ticket, string name, CancellationToken token) =>
        Task.FromResult(new MobileEndpoint("localhost", 1, "pin", name, ticket));
}
