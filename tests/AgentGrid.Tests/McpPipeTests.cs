// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the local same-user boundary with actual pipe connections.</summary>
internal sealed class McpPipeTests
{
    /// <summary>Example credential with no external authority.</summary>
    private const string Credential = "test-client";

    /// <summary>Read-only tool.</summary>
    private const string Tool = "projects_list";

    /// <summary>Empty JSON arguments.</summary>
    private const string Arguments = "{}";

    /// <summary>Response payload.</summary>
    private const string Answer = "{\"projects\":[]}";

    /// <summary>Several exchanges preserve endpoint ownership and exact request values.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RoundTripAndExclusiveOwnership()
    {
        var name = Name();
        var count = 0;
        using var server = new McpPipeServer(name, (credential, tool, arguments, token) =>
        {
            token.ThrowIfCancellationRequested();
            if (credential != Credential || tool != Tool || arguments != Arguments)
            {
                throw new InvalidOperationException("Unexpected request.");
            }

            _ = Interlocked.Increment(ref count);
            return Task.FromResult(Answer);
        });
        server.Start();
        server.Start();
        using var duplicate = new McpPipeServer(name, static (_, _, _, _) => Task.FromResult(Arguments));
        await Assert.That(duplicate.Start).Throws<IOException>();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        await Assert.That(await McpPipeClient.CallAsync(name, Credential, Tool, Arguments, timeout.Token)).IsEqualTo(Answer);
        await Assert.That(await McpPipeClient.CallAsync(name, Credential, Tool, Arguments, timeout.Token)).IsEqualTo(Answer);
        const int expected = 2;
        await Assert.That(count).IsEqualTo(expected);
        await Assert.That(duplicate.Start).Throws<IOException>();
    }

    /// <summary>Dispatch refusals do not expose exception details and do not end the listener.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task DenialAndRecovery()
    {
        var name = Name();
        const string privateText = "private-owner-token";
        using var server = new McpPipeServer(name, static (credential, _, _, _) => credential == Credential
            ? Task.FromResult(Answer)
            : throw new InvalidOperationException(privateText));
        server.Start();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        string? refusal = null;
        try
        {
            _ = await McpPipeClient.CallAsync(name, "wrong", Tool, Arguments, timeout.Token);
        }
        catch (InvalidOperationException error)
        {
            refusal = error.Message;
        }

        await Assert.That(refusal).IsNotNull();
        await Assert.That(refusal!).DoesNotContain(privateText);
        await Assert.That(await McpPipeClient.CallAsync(name, Credential, Tool, Arguments, timeout.Token)).IsEqualTo(Answer);
    }

    /// <summary>An oversized frame is rejected before dispatch and the next client can connect.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task OversizedFrameDoesNotDispatch()
    {
        var name = Name();
        var count = 0;
        using var server = new McpPipeServer(name, (_, _, _, _) =>
        {
            _ = Interlocked.Increment(ref count);
            return Task.FromResult(Answer);
        });
        server.Start();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        await using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
        {
            await pipe.ConnectAsync(timeout.Token);
            var header = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(header, McpPipeFrame.MaximumToken + 1);
            await pipe.WriteAsync(header, timeout.Token);
            await pipe.FlushAsync(timeout.Token);
            var result = new byte[1];
            await Assert.That(await pipe.ReadAsync(result, timeout.Token)).IsEqualTo(0);
        }

        await Assert.That(count).IsEqualTo(0);
        await Assert.That(await McpPipeClient.CallAsync(name, Credential, Tool, Arguments, timeout.Token)).IsEqualTo(Answer);
        await Assert.That(count).IsEqualTo(1);
    }

    /// <summary>Master shutdown cancels dispatch and closes the waiting client.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task DisposalCancelsDispatch()
    {
        var name = Name();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new McpPipeServer(name, async (_, _, _, token) =>
        {
            entered.SetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return Arguments;
            }
            finally
            {
                cancelled.SetResult();
            }
        });
        try
        {
            server.Start();
            using var timeout = new CancellationTokenSource(Wait.Patience);
            var call = McpPipeClient.CallAsync(name, Credential, Tool, Arguments, timeout.Token);
            await entered.Task.WaitAsync(timeout.Token);
            server.Dispose();
            await cancelled.Task.WaitAsync(timeout.Token);
            await Assert.That(async () => await call).Throws<IOException>();
            await Assert.That(server.Start).Throws<ObjectDisposedException>();
        }
        finally
        {
            server.Dispose();
        }
    }

    /// <summary>Input cannot select a pipe path and cancellation stops connection attempts.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task InvalidNameAndCancelledConnection()
    {
        await Assert.That(static () => McpPipeFrame.RequireName("../other-user")).Throws<ArgumentException>();
        using var timeout = new CancellationTokenSource();
        await timeout.CancelAsync();
        await Assert.That(async () => await McpPipeClient.CallAsync(Name(), Credential, Tool, Arguments, timeout.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>Creates a short endpoint with no ambient authority.</summary>
    /// <returns>The unique name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Name() => $"ag-mcp-{Guid.NewGuid():N}";
}
