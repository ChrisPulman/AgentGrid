// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Text;
using AgentGrid.App.Services.Mobile;
using AgentGrid.Core.Mobile;
using AgentGrid.Mobile;
using AgentGrid.Mobile.Client;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises pairing and durable authorization over the real certificate-pinned listener.</summary>
internal sealed class MobileHostTests
{
    /// <summary>The immediate follow-up action.</summary>
    private const string SteerAction = "steer";

    /// <summary>The deferred follow-up action.</summary>
    private const string QueueAction = "queue";

    /// <summary>The two independently paired clients.</summary>
    private const int PairedCount = 2;

    /// <summary>Tickets are one-use, cancellable and capture the owner's exact optional permissions.</summary>
    /// <returns>The TLS checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PairingConsent() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var host = new MobileHost(folder.Path, Empty, static () => []);
        host.Start(System.Net.IPAddress.Loopback.ToString(), 0);
        var ticket = host.Offer(true, false, true, false);
        var first = await MobileTransport.PairAsync(ticket, "Review phone", default);
        var inbox = await MobileTransport.SendAsync(first, new("list"), default);
        await Assert.That(inbox.Grants).IsEqualTo(new(true, false, true, false));
        await Assert.That(host.Devices.Length).IsEqualTo(1);
        await Assert.That(host.Devices[0].Id).IsEqualTo(first.DeviceId);
        var taskId = Guid.NewGuid();
        await Assert.That(PhoneRuntime.TryReadAlert(first.DeviceId, taskId.ToString("D"), out var destination)).IsTrue();
        await Assert.That(destination).IsEqualTo(taskId);
        await Assert.That(host.Devices[0].MayReview).IsTrue();
        await Assert.That(host.Devices[0].MayAnswer).IsFalse();
        await Assert.That(host.Devices[0].MayQueue).IsTrue();
        await Assert.That(host.Devices[0].Alerts).IsFalse();
        await Assert.That(async () => await MobileTransport.PairAsync(ticket, "Replay", default)).Throws<AuthenticationException>();
        var cancelled = host.Offer(false, false, false, false);
        host.CancelOffer();
        await Assert.That(async () => await MobileTransport.PairAsync(cancelled, "Cancelled", default)).Throws<AuthenticationException>();
        var second = await MobileTransport.PairAsync(host.Offer(false, true, false, true), "Approval tablet", default);
        await Assert.That(host.Devices.Length).IsEqualTo(PairedCount);
        await Assert.That(host.Devices[1].MayReview).IsFalse();
        await Assert.That(host.Devices[1].MayAnswer).IsTrue();
        await Assert.That(host.Devices[1].MayQueue).IsFalse();
        await Assert.That(host.Devices[1].Alerts).IsTrue();
        var profile = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(Path.Combine(folder.Path, "mobile", "access.json")));
        await Assert.That(profile.Contains(first.Token, StringComparison.Ordinal)).IsFalse();
        await Assert.That(profile.Contains(second.Token, StringComparison.Ordinal)).IsFalse();
        await Assert.That(profile.Contains(ticket, StringComparison.Ordinal)).IsFalse();
        host.Revoke(first.DeviceId);
        await Assert.That(async () => await MobileTransport.SendAsync(first, new("list"), default)).Throws<AuthenticationException>();
        await Assert.That((await MobileTransport.SendAsync(second, new("list"), default)).Error).IsEmpty();
        await Assert.That(host.Devices.Length).IsEqualTo(1);
        await Assert.That(host.Devices[0].Id).IsEqualTo(second.DeviceId);
        await host.StopAsync();
    });

    /// <summary>A committed follow-up receipt survives disposal and rejects a changed replay.</summary>
    /// <param name="action">The follow-up delivery operation.</param>
    /// <returns>The restart checks.</returns>
    [Test]
    [Arguments(QueueAction)]
    [Arguments(SteerAction)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DurableQueueReceipt(string action) => HeadlessApp.RunAsync(async () =>
    {
        using var folder = new TestFolder();
        var calls = 0;
        Func<MobileDevice, MobileRequest, CancellationToken, Task<MobileReply>> handle = (_, _, _) =>
        {
            _ = Interlocked.Increment(ref calls);
            return Task.FromResult(new MobileReply { Text = "Accepted follow-up." });
        };

        MobileEndpoint endpoint;
        var order = new MobileRequest(action) { TaskId = Guid.NewGuid(), OrderId = Guid.NewGuid(), Text = "Keep this delivery stable" };
        await using (var host = new MobileHost(folder.Path, handle, static () => []))
        {
            host.Start(System.Net.IPAddress.Loopback.ToString(), 0);
            endpoint = await MobileTransport.PairAsync(host.Offer(false, false, true, false), "Queue phone", default);
            await Assert.That((await MobileTransport.SendAsync(endpoint, order, default)).Error).IsEmpty();
            await Assert.That((await MobileTransport.SendAsync(endpoint, order, default)).Text).IsEqualTo("Accepted follow-up.");
            var changedAction = order with { Action = action == QueueAction ? SteerAction : QueueAction };
            await Assert.That((await MobileTransport.SendAsync(endpoint, changedAction, default)).Error.Length > 0).IsTrue();
            await Assert.That((await MobileTransport.SendAsync(endpoint, order, default)).Error).IsEmpty();
            await Assert.That(calls).IsEqualTo(1);
        }

        await using (var restored = new MobileHost(folder.Path, handle, static () => []))
        {
            await Assert.That(restored.Enabled).IsTrue();
            await Assert.That((await MobileTransport.SendAsync(endpoint, order, default)).Error).IsEmpty();
            await Assert.That(calls).IsEqualTo(1);
            var conflict = await MobileTransport.SendAsync(endpoint, order with { Text = "Changed payload" }, default);
            await Assert.That(conflict.Error.Length > 0).IsTrue();
            await Assert.That(calls).IsEqualTo(1);
            await restored.StopAsync();
        }

        await using var stopped = new MobileHost(folder.Path, Empty, static () => []);
        await Assert.That(stopped.Enabled).IsFalse();
        await Assert.That(stopped.Devices.Length).IsEqualTo(1);
    });

    /// <summary>Ambiguous steering receipts stay pending across replay and permission denial never dispatches.</summary>
    /// <returns>The listener checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task UncertainSteeringIsNotRetried() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        var calls = 0;
        Func<MobileDevice, MobileRequest, CancellationToken, Task<MobileReply>> handle = (_, _, _) =>
        {
            _ = Interlocked.Increment(ref calls);
            return Task.FromResult(new MobileReply { Error = "Delivery uncertain.", DeliveryUncertain = true });
        };

        await using var host = new MobileHost(folder.Path, handle, static () => []);
        host.Start(System.Net.IPAddress.Loopback.ToString(), 0);
        var denied = await MobileTransport.PairAsync(host.Offer(false, false, false, false), "Read-only phone", default);
        var order = new MobileRequest(SteerAction) { TaskId = Guid.NewGuid(), OrderId = Guid.NewGuid(), Text = "Change direction" };
        await Assert.That((await MobileTransport.SendAsync(denied, order, default)).Error.Length > 0).IsTrue();
        await Assert.That(calls).IsEqualTo(0);
        var allowed = await MobileTransport.PairAsync(host.Offer(false, false, true, false), "Steering phone", default);
        await Assert.That((await MobileTransport.SendAsync(allowed, order, default)).DeliveryUncertain).IsTrue();
        var replay = await MobileTransport.SendAsync(allowed, order, default);
        await Assert.That(replay.DeliveryUncertain).IsTrue();
        await Assert.That(replay.Error.Length > 0).IsTrue();
        await Assert.That(calls).IsEqualTo(1);
        await host.StopAsync();
    });

    /// <summary>Reconnects both ends of a real mobile session after a lost queue acknowledgement.</summary>
    /// <returns>The persisted replay and revocation checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReconnectDeliversOnce() => HeadlessApp.RunAsync(static async () =>
    {
        using var desktop = new TestFolder();
        using var phone = new TestFolder();
        const int KeyLength = 32;
        var key = System.Security.Cryptography.RandomNumberGenerator.GetBytes(KeyLength);
        var task = new MobileTask(Guid.NewGuid(), "Reconnect", "Running", true, false);
        var deliveries = 0;
        Func<MobileDevice, MobileRequest, CancellationToken, Task<MobileReply>> handle = (_, request, _) =>
        {
            if (request.Action == QueueAction)
            {
                _ = Interlocked.Increment(ref deliveries);
            }

            return Task.FromResult(new MobileReply { Tasks = [task] });
        };

        using (var session = new MobileSession(phone.Path, key))
        {
            await using (var host = new MobileHost(desktop.Path, handle, static () => []))
            {
                host.Start(System.Net.IPAddress.Loopback.ToString(), 0);
                await session.PairAsync(host.Offer(false, false, true, false), "Reconnect phone", default);
                await session.RefreshAsync(Guid.Empty, default);
            }

            await session.SaveFollowUpAsync(task.TaskId, "Resume this work", default);
            await session.RefreshAsync(Guid.Empty, default);
            await Assert.That(session.Online).IsFalse();
            await Assert.That(session.Tasks[0]).IsEqualTo(task);
            await Assert.That(deliveries).IsEqualTo(0);
        }

        await using (var host = new MobileHost(desktop.Path, handle, static () => []))
        {
            using var retry = new MobileSession(phone.Path, key, MobileTransport.PairAsync, LoseReplyAsync);
            await retry.RefreshAsync(Guid.Empty, default);
            await Assert.That(deliveries).IsEqualTo(1);
            await Assert.That(retry.Pending).IsEqualTo(1);
        }

        await using var restored = new MobileHost(desktop.Path, handle, static () => []);
        using var resumed = new MobileSession(phone.Path, key);
        await resumed.RefreshAsync(Guid.Empty, default);
        await Assert.That(resumed.Pending).IsEqualTo(0);
        await Assert.That(deliveries).IsEqualTo(1);
        restored.Revoke(resumed.DeviceId);
        await Assert.That(async () => await resumed.RefreshAsync(Guid.Empty, default)).Throws<AuthenticationException>();
        await Assert.That(resumed.Paired).IsFalse();
        await Assert.That(resumed.Tasks).IsEmpty();
    });

    /// <summary>Push destinations require owner opt-in and are removed on revocation.</summary>
    /// <returns>The real TLS authorization checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PushConsentAndRevocation() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var host = new MobileHost(folder.Path, Empty, static () => []);
        host.Start(System.Net.IPAddress.Loopback.ToString(), 0);
        var denied = await MobileTransport.PairAsync(host.Offer(false, false, false, false), "No alerts", default);
        var allowed = await MobileTransport.PairAsync(host.Offer(false, false, false, true), "Alert phone", default);
        var registration = new MobileRequest("push") { Platform = "android", PushToken = "test-native-destination" };
        var rejected = await MobileTransport.SendAsync(denied, registration, default);
        await Assert.That(rejected.Error).Contains("not permitted");
        var accepted = await MobileTransport.SendAsync(allowed, registration, default);
        await Assert.That(accepted.Error).IsEmpty();
        await Assert.That(accepted.DeviceId).IsEqualTo(allowed.DeviceId);
        var path = Path.Combine(folder.Path, "mobile", "access.json");
        await Assert.That((await File.ReadAllTextAsync(path)).Contains(registration.PushToken, StringComparison.Ordinal)).IsTrue();
        host.Revoke(allowed.DeviceId);
        await Assert.That(async () => await MobileTransport.SendAsync(allowed, registration, default)).Throws<AuthenticationException>();
        await Assert.That((await File.ReadAllTextAsync(path)).Contains(registration.PushToken, StringComparison.Ordinal)).IsFalse();
        await Assert.That((await MobileTransport.SendAsync(denied, new("list"), default)).Error).IsEmpty();
        await host.StopAsync();
    });

    /// <summary>Simulates a lost acknowledgement after a successful TLS request.</summary>
    /// <param name="endpoint">Paired Master.</param>
    /// <param name="request">Queued operation.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>The interrupted exchange.</returns>
    /// <exception cref="IOException">The response was dropped.</exception>
    private static async Task<MobileReply> LoseReplyAsync(MobileEndpoint endpoint, MobileRequest request, CancellationToken token)
    {
        _ = await MobileTransport.SendAsync(endpoint, request, token);
        throw new IOException("Lost acknowledgement");
    }

    /// <summary>Returns a successful scoped operation without touching desktop state.</summary>
    /// <param name="device">Authenticated device.</param>
    /// <param name="request">Requested operation.</param>
    /// <param name="token">Cancellation token.</param>
    /// <returns>A successful reply.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<MobileReply> Empty(MobileDevice device, MobileRequest request, CancellationToken token) => Task.FromResult(new MobileReply());
}
