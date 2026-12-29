// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises the consenting Master's browser route through a real encrypted node and local pipe.</summary>
internal sealed class BrowserRelayTests
{
    /// <summary>A local caller receives the consenting Master's response through the paired node.</summary>
    /// <returns>The authenticated exchange.</returns>
    [Test]
    internal async Task DeliversAuthenticatedRequests()
    {
        await using var node = new TestNode();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        using var owner = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        const string request = "{\"method\":\"browser_snapshot\",\"text\":\"héllo\"}";
        const string response = "{\"content\":\"Master browser\"}";
        var relay = BrowserRelay.RunAsync(
            node.Endpoint,
            pipe,
            secret,
            (json, cancellation) =>
            {
                _ = received.TrySetResult(json);
                return Task.FromResult(response);
            },
            () => ready.TrySetResult(),
            owner.Token);
        try
        {
            await WaitForSignalAsync(ready.Task, relay, timeout.Token);
            await Assert.That(await BrowserPipe.CallAsync(pipe, secret, request, timeout.Token)).IsEqualTo(response);
            await Assert.That(await received.Task.WaitAsync(timeout.Token)).IsEqualTo(request);
        }
        finally
        {
            await StopAsync(owner, relay);
        }
    }

    /// <summary>An incorrect local credential never reaches the Master and does not consume the valid endpoint.</summary>
    /// <returns>The rejected and successful exchanges.</returns>
    [Test]
    internal async Task RejectsWrongSecretBeforeDispatch()
    {
        await using var node = new TestNode();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        using var owner = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var relay = BrowserRelay.RunAsync(
            node.Endpoint,
            pipe,
            secret,
            (_, _) =>
            {
                _ = Interlocked.Increment(ref calls);
                return Task.FromResult("{}");
            },
            () => ready.TrySetResult(),
            owner.Token);
        try
        {
            await WaitForSignalAsync(ready.Task, relay, timeout.Token);
            await Assert.That(() => BrowserPipe.CallAsync(pipe, Secrets.CreateToken(), "{}", timeout.Token)).Throws<InvalidOperationException>();
            await Assert.That(Volatile.Read(ref calls)).IsEqualTo(0);
            await Assert.That(await BrowserPipe.CallAsync(pipe, secret, "{}", timeout.Token)).IsEqualTo("{}");
            await Assert.That(Volatile.Read(ref calls)).IsEqualTo(1);
        }
        finally
        {
            await StopAsync(owner, relay);
        }
    }

    /// <summary>A node with an incorrect pin or pairing credential cannot expose a browser pipe or invoke the Master.</summary>
    /// <param name="wrongPin">Whether the peer certificate pin rather than the pairing token is incorrect.</param>
    /// <returns>The refused encrypted handshake.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task RefusesUnpairedCredentials(bool wrongPin)
    {
        await using var node = new TestNode();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var ready = false;
        var calls = 0;
        var endpoint = wrongPin
            ? node.Endpoint with { Fingerprint = Secrets.Hash(Secrets.CreateToken()) }
            : node.Endpoint with { Token = Secrets.CreateToken() };
        await Assert.That(() => BrowserRelay.RunAsync(
            endpoint,
            Guid.NewGuid().ToString("N"),
            Secrets.CreateToken(),
            (_, _) =>
            {
                _ = Interlocked.Increment(ref calls);
                return Task.FromResult("{}");
            },
            () => ready = true,
            timeout.Token)).Throws<IOException>();
        await Assert.That(ready).IsFalse();
        await Assert.That(Volatile.Read(ref calls)).IsEqualTo(0);
    }

    /// <summary>Stopping the Master cancels a pending browser operation and closes its local caller.</summary>
    /// <returns>The revoked exchange and relay shutdown.</returns>
    [Test]
    internal async Task MasterStopCancelsPendingRequest()
    {
        await using var node = new TestNode();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        using var owner = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var relay = BrowserRelay.RunAsync(
            node.Endpoint,
            pipe,
            secret,
            async (request, token) =>
            {
                _ = entered.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    return "{}";
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    _ = canceled.TrySetResult();
                    throw;
                }
            },
            () => ready.TrySetResult(),
            owner.Token);
        try
        {
            await WaitForSignalAsync(ready.Task, relay, timeout.Token);
            var call = BrowserPipe.CallAsync(pipe, secret, "{}", timeout.Token);
            await WaitForSignalAsync(entered.Task, call, timeout.Token);
            await owner.CancelAsync();
            await canceled.Task.WaitAsync(timeout.Token);
            await Assert.That(() => call).Throws<IOException>();
        }
        finally
        {
            await StopAsync(owner, relay);
        }
    }

    /// <summary>Surface early transport failures instead of waiting for a signal that can no longer arrive.</summary>
    /// <param name="signal">Expected milestone.</param>
    /// <param name="operation">Transport supplying the milestone.</param>
    /// <param name="token">Test deadline.</param>
    /// <returns>The observed milestone.</returns>
    private static async Task WaitForSignalAsync(Task signal, Task operation, CancellationToken token)
    {
        var first = await Task.WhenAny(signal, operation).WaitAsync(token);
        await first;
        await Assert.That(signal.IsCompletedSuccessfully).IsTrue();
    }

    /// <summary>Stops a relay and bounds cleanup even when a transport operation fails.</summary>
    /// <param name="owner">The Master's lifetime.</param>
    /// <param name="relay">The relay lifetime task.</param>
    /// <returns>The completed shutdown.</returns>
    private static async Task StopAsync(CancellationTokenSource owner, Task relay)
    {
        await owner.CancelAsync();
        try
        {
            await relay.WaitAsync(Wait.Patience);
        }
        catch (OperationCanceledException) when (owner.IsCancellationRequested)
        {
            // Relay cancellation is an expected owner shutdown result.
        }
    }
}
