// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Authentication;
using System.Security.Cryptography;
using AgentGrid.Core.Mobile;
using AgentGrid.Mobile.Client;

namespace AgentGrid.Tests;

/// <summary>Checks isolation and encrypted persistence for multiple Masters.</summary>
internal sealed class MobileMultiMasterTests
{
    /// <summary>First registration.</summary>
    private const string First = "first";

    /// <summary>Second registration.</summary>
    private const string Second = "second";

    /// <summary>Default phone.</summary>
    private const string Phone = "phone";

    /// <summary>Previous single registration.</summary>
    private const string Legacy = "legacy";

    /// <summary>Expected saved devices.</summary>
    private const int Both = 2;

    /// <summary>The secure storage key size.</summary>
    private const int KeySize = 32;

    /// <summary>The fake transport port.</summary>
    private const int Port = 1234;

    /// <summary>Each Master retains its own queue and alert consent across restart.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task SwitchingAndRestartPreserveIsolatedState()
    {
        using var folder = new Fakes.TestFolder();
        var key = RandomNumberGenerator.GetBytes(KeySize);
        using (var session = new MobileSession(folder.Path, key, Pair, Send))
        {
            await session.PairAsync(First, Phone, default);
            await session.SaveFollowUpAsync(Guid.NewGuid(), "first private draft", default);
            await Assert.That(session.ConfirmAlerts(First)).IsTrue();
            await session.PairAsync(Second, Phone, default);
            await Assert.That(session.Pending).IsEqualTo(0);
            await Assert.That(session.AlertDevice).IsEqualTo(string.Empty);
            await session.SaveFollowUpAsync(Guid.NewGuid(), "second private draft", default);
            session.SelectMaster(First);
            await Assert.That(session.Pending).IsEqualTo(1);
            await Assert.That(session.AlertDevice).IsEqualTo(First);
        }

        using var restored = new MobileSession(folder.Path, key, Pair, Send);
        await Assert.That(restored.Masters.Length).IsEqualTo(Both);
        await Assert.That(restored.DeviceId).IsEqualTo(First);
        restored.Forget();
        await Assert.That(restored.DeviceId).IsEqualTo(Second);
        await Assert.That(restored.Pending).IsEqualTo(1);
        await Assert.That(restored.Masters.Length).IsEqualTo(1);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(folder.Path, "session.bin"));
        await Assert.That(System.Text.Encoding.UTF8.GetString(bytes).Contains("second private draft", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>A duplicate registration cannot inherit or replace an existing profile.</summary>
    /// <returns>The isolation checks.</returns>
    [Test]
    internal async Task DuplicateRegistrationIsRejected()
    {
        using var folder = new Fakes.TestFolder();
        using var session = new MobileSession(folder.Path, RandomNumberGenerator.GetBytes(KeySize), Pair, Send);
        await session.PairAsync(First, Phone, default);
        await session.SaveFollowUpAsync(Guid.NewGuid(), "keep private", default);
        await Assert.That(async () => await session.PairAsync(First, "another", default)).Throws<InvalidOperationException>();
        await Assert.That(session.Masters.Length).IsEqualTo(1);
        await Assert.That(session.Masters[0].Host).IsEqualTo(Phone);
        await Assert.That(session.Pending).IsEqualTo(1);
    }

    /// <summary>Legacy single snapshots migrate without discarding credentials or drafts.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task LegacySnapshotRemainsAvailableAfterAdditionalPairing()
    {
        using var folder = new Fakes.TestFolder();
        var key = RandomNumberGenerator.GetBytes(KeySize);
        using (var store = new MobileStore(folder.Path, key))
        {
            store.Save(new() { Endpoint = await Pair(Legacy, Phone, default), AlertsEnabled = true, Outbox = [new("queue") { OrderId = Guid.NewGuid(), Text = "legacy draft" }] });
        }

        using var session = new MobileSession(folder.Path, key, Pair, Send);
        await session.PairAsync("new", Phone, default);
        session.SelectMaster(Legacy);
        await Assert.That(session.Pending).IsEqualTo(1);
        await Assert.That(session.AlertDevice).IsEqualTo(Legacy);
    }

    /// <summary>Revocation removes only the active Master's private state.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task RevocationPreservesOtherMaster()
    {
        using var folder = new Fakes.TestFolder();
        using var session = new MobileSession(folder.Path, RandomNumberGenerator.GetBytes(KeySize), Pair, static (_, _, _) => Task.FromException<MobileReply>(new AuthenticationException()));
        await session.PairAsync(First, Phone, default);
        await session.SaveFollowUpAsync(Guid.NewGuid(), "retained", default);
        await session.PairAsync(Second, Phone, default);
        await Assert.That(async () => await session.RefreshAsync(Guid.Empty, default)).Throws<AuthenticationException>();
        await Assert.That(session.DeviceId).IsEqualTo(First);
        await Assert.That(session.Pending).IsEqualTo(1);
        await Assert.That(session.Masters.Length).IsEqualTo(1);
    }

    /// <summary>A response from a previously selected Master cannot update the new cache.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task SwitchingRejectsAnInflightResponse()
    {
        using var folder = new Fakes.TestFolder();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<MobileReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<MobileReply> Delayed(MobileEndpoint endpoint, MobileRequest request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (endpoint.DeviceId == Second && request.Action == "list")
            {
                entered.SetResult();
            }
            else
            {
                entered.SetException(new InvalidOperationException("Unexpected request."));
            }

            return response.Task;
        }

        using var session = new MobileSession(folder.Path, RandomNumberGenerator.GetBytes(KeySize), Pair, Delayed);
        await session.PairAsync(First, Phone, default);
        await session.PairAsync(Second, Phone, default);
        var refresh = session.RefreshAsync(Guid.Empty, default);
        await entered.Task;
        session.SelectMaster(First);
        response.SetResult(new());
        await Assert.That(async () => await refresh).Throws<OperationCanceledException>();
        await Assert.That(session.DeviceId).IsEqualTo(First);
        await Assert.That(session.Online).IsFalse();
    }

    /// <summary>Creates an isolated endpoint.</summary>
    /// <param name="ticket">The endpoint identifier.</param>
    /// <param name="name">The phone name.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The paired endpoint.</returns>
    private static Task<MobileEndpoint> Pair(string ticket, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new MobileEndpoint(name, Port, "fingerprint", Convert.ToHexString(RandomNumberGenerator.GetBytes(KeySize)), ticket));
    }

    /// <summary>Returns an empty successful host reply.</summary>
    /// <param name="endpoint">The paired endpoint.</param>
    /// <param name="request">The operation.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The successful reply.</returns>
    private static Task<MobileReply> Send(MobileEndpoint endpoint, MobileRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Task.FromResult(new MobileReply());
    }
}
