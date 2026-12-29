// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.IO.Pipes;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the local browser relay's framing and caller lifetime boundary.</summary>
internal sealed class BrowserPipeTests
{
    /// <summary>Checks authentication, large responses, and exclusive endpoint ownership.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task AuthenticatedRoundTripAndOwnership()
    {
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        var answer = new string('a', McpPipeFrame.MaximumBytes + 1);
        var calls = 0;
        using var ending = new CancellationTokenSource(Wait.Patience);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<string, CancellationToken, Task<string>> dispatch = (request, token) =>
        {
            token.ThrowIfCancellationRequested();
            _ = Interlocked.Increment(ref calls);
            return Task.FromResult(request == "{}" ? answer : throw new InvalidOperationException("Unexpected request."));
        };
        var server = BrowserPipe.ServeAsync(pipe, secret, dispatch, () => SignalAsync(ready), ending.Token);
        try
        {
            await ready.Task.WaitAsync(ending.Token);
            await Assert.That(async () => await BrowserPipe.ServeAsync(pipe, secret, static (_, _) => Task.FromResult("{}"), static () => Task.CompletedTask, ending.Token)).Throws<IOException>();
            await Assert.That(async () => await BrowserPipe.CallAsync(pipe, Secrets.CreateToken(), "{}", ending.Token)).Throws<InvalidOperationException>();
            await Assert.That(calls).IsEqualTo(0);
            await Assert.That(await BrowserPipe.CallAsync(pipe, secret, "{}", ending.Token)).IsEqualTo(answer);
            await Assert.That(calls).IsEqualTo(1);
        }
        finally
        {
            await ending.CancelAsync();
            await server;
        }
    }

    /// <summary>Rejects an oversized request before calling browser code and recovers.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task OversizedRequestDoesNotDispatch()
    {
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        var calls = 0;
        using var ending = new CancellationTokenSource(Wait.Patience);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<string, CancellationToken, Task<string>> dispatch = (_, _) =>
        {
            _ = Interlocked.Increment(ref calls);
            return Task.FromResult("{}");
        };
        var server = BrowserPipe.ServeAsync(pipe, secret, dispatch, () => SignalAsync(ready), ending.Token);
        try
        {
            await ready.Task.WaitAsync(ending.Token);
            await using (var client = new NamedPipeClientStream(".", $"ag-browser-{pipe}", PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            {
                await client.ConnectAsync(ending.Token);
                await McpPipeFrame.WriteAsync(client, secret, McpPipeFrame.MaximumToken, ending.Token);
                var header = new byte[sizeof(int)];
                BinaryPrimitives.WriteInt32LittleEndian(header, BrowserPipe.MaximumRequest + 1);
                await client.WriteAsync(header, ending.Token);
                await client.FlushAsync(ending.Token);
                await Assert.That(await client.ReadAsync(new byte[1], ending.Token)).IsEqualTo(0);
            }

            await Assert.That(calls).IsEqualTo(0);
            await Assert.That(await BrowserPipe.CallAsync(pipe, secret, "{}", ending.Token)).IsEqualTo("{}");
            await Assert.That(calls).IsEqualTo(1);
        }
        finally
        {
            await ending.CancelAsync();
            await server;
        }
    }

    /// <summary>Closing the CLI cancels a pending browser operation.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task DisconnectedCallerCancelsDispatch()
    {
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        using var ending = new CancellationTokenSource(Wait.Patience);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<string, CancellationToken, Task<string>> dispatch = async (_, token) =>
        {
            entered.SetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return "{}";
            }
            finally
            {
                cancelled.SetResult();
            }
        };
        var server = BrowserPipe.ServeAsync(pipe, secret, dispatch, () => SignalAsync(ready), ending.Token);
        try
        {
            await ready.Task.WaitAsync(ending.Token);
            await using (var client = new NamedPipeClientStream(".", $"ag-browser-{pipe}", PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            {
                await client.ConnectAsync(ending.Token);
                await McpPipeFrame.WriteAsync(client, secret, McpPipeFrame.MaximumToken, ending.Token);
                await McpPipeFrame.WriteAsync(client, "{}", BrowserPipe.MaximumRequest, ending.Token);
                await client.FlushAsync(ending.Token);
                await entered.Task.WaitAsync(ending.Token);
            }

            await cancelled.Task.WaitAsync(ending.Token);
        }
        finally
        {
            await ending.CancelAsync();
            await server;
        }
    }

    /// <summary>Only random endpoint identifiers are accepted.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task InvalidEndpointIsRejected() =>
        await Assert.That(static async () => await BrowserPipe.CallAsync("../pipe", Secrets.CreateToken(), "{}", CancellationToken.None)).Throws<ArgumentException>();

    /// <summary>Immediate reconnects after refusal retain the reserved endpoint on every exchange.</summary>
    /// <returns>The rejected and authenticated exchanges.</returns>
    [Test]
    internal async Task RepeatedRefusalsAllowImmediateAuthenticatedReconnects()
    {
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        using var ending = new CancellationTokenSource(Wait.Patience);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = BrowserPipe.ServeAsync(pipe, secret, static (request, _) => Task.FromResult(request), () => SignalAsync(ready), ending.Token);
        try
        {
            await ready.Task.WaitAsync(ending.Token);
            const int exchanges = 32;
            for (var index = 0; index < exchanges; index++)
            {
                await Assert.That(() => BrowserPipe.CallAsync(pipe, Secrets.CreateToken(), "{}", ending.Token)).Throws<InvalidOperationException>();
                await Assert.That(await BrowserPipe.CallAsync(pipe, secret, "{}", ending.Token)).IsEqualTo("{}");
            }
        }
        finally
        {
            await ending.CancelAsync();
            await server;
        }
    }

    /// <summary>A failed readiness write releases the reserved endpoint without accepting a request.</summary>
    /// <returns>The listener startup checks.</returns>
    [Test]
    internal async Task FailedReadinessReleasesPipe()
    {
        var pipe = Guid.NewGuid().ToString("N");
        var secret = Secrets.CreateToken();
        using var ending = new CancellationTokenSource(Wait.Patience);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = BrowserPipe.ServeAsync(pipe, secret, static (_, _) => Task.FromResult("{}"), () => ready.Task, ending.Token);
        await Assert.That(server.IsCompleted).IsFalse();
        ready.SetException(new IOException("Startup failed."));
        await Assert.That(() => server.WaitAsync(ending.Token)).Throws<IOException>();
        var retry = BrowserPipe.ServeAsync(pipe, secret, static (_, _) => Task.FromResult("{}"), static () => Task.CompletedTask, ending.Token);
        await ending.CancelAsync();
        await retry;
    }

    /// <summary>Reports listener startup to the test client.</summary>
    /// <param name="ready">Startup observer.</param>
    /// <returns>The completed notification.</returns>
    private static Task SignalAsync(TaskCompletionSource ready)
    {
        ready.SetResult();
        return Task.CompletedTask;
    }
}
