// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks shutdown when transport reads or browser dispatch do not observe cancellation.</summary>
internal sealed class BrowserRelayShutdownTests
{
    /// <summary>Stopping an idle grant must close the stream even before the first request.</summary>
    /// <returns>The bounded idle shutdown check.</returns>
    [Test]
    internal async Task OwnerStopClosesIdleRead()
    {
        await using var stream = new ClosingReadStream();
        stream.Position = stream.Length;
        await VerifyIdleAsync(stream);
    }

    /// <summary>Owner shutdown closes the transport before awaiting a pending read and dispatcher.</summary>
    /// <returns>The bounded relay shutdown.</returns>
    [Test]
    internal async Task OwnerStopClosesUncancelableReadAndDispatch()
    {
        await using var stream = new ClosingReadStream();
        await VerifyShutdownAsync(stream);
    }

    /// <summary>Checks idle cancellation within the lifetime of the transport.</summary>
    /// <param name="stream">An idle connection with a non-cancelable read.</param>
    /// <returns>The shutdown assertions.</returns>
    private static async Task VerifyIdleAsync(Stream stream)
    {
        using var owner = new CancellationTokenSource();
        var relay = BrowserRelay.ServeRequestsAsync(
            stream,
            static (_, _) => throw new InvalidOperationException("An idle grant cannot dispatch."),
            owner.Token);
        await Assert.That(relay.IsCompleted).IsFalse();
        await owner.CancelAsync();
        await Assert.That(() => relay.WaitAsync(Wait.Patience)).Throws<OperationCanceledException>();
        await Assert.That(stream.CanRead).IsFalse();
    }

    /// <summary>Waits for the complete relay lifetime within the stream lifetime.</summary>
    /// <param name="stream">The active connection.</param>
    /// <returns>The assertions.</returns>
    private static async Task VerifyShutdownAsync(Stream stream)
    {
        using var timeout = new CancellationTokenSource(Wait.Patience);
        using var owner = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var relay = BrowserRelay.ServeRequestsAsync(
            stream,
            (_, _) =>
            {
                _ = entered.TrySetResult();
                return pending.Task;
            },
            owner.Token);
        try
        {
            await entered.Task.WaitAsync(timeout.Token);
            await owner.CancelAsync();
            await Assert.That(() => relay.WaitAsync(timeout.Token)).Throws<OperationCanceledException>();
            await Assert.That(stream.CanRead).IsFalse();
            await Assert.That(pending.Task.IsCompleted).IsFalse();
        }
        finally
        {
            _ = pending.TrySetResult("{}");
            await owner.CancelAsync();
            try
            {
                await relay;
            }
            catch (OperationCanceledException) when (owner.IsCancellationRequested)
            {
                // The assertion above checks the cancellation result.
            }
        }
    }

    /// <summary>Supplies one request followed by a read that completes only when the transport closes.</summary>
    private sealed class ClosingReadStream : MemoryStream
    {
        /// <summary>Length of the empty object.</summary>
        private const byte PayloadSize = 2;

        /// <summary>The pending transport read.</summary>
        private readonly TaskCompletionSource<int> _read = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Initializes a new instance of the <see cref="ClosingReadStream"/> class.</summary>
        internal ClosingReadStream()
            : base([PayloadSize, 0, 0, 0, (byte)'{', (byte)'}'])
        {
        }

        /// <inheritdoc/>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position < Length ? base.ReadAsync(buffer, cancellationToken) : new(_read.Task);

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _ = _read.TrySetException(new ObjectDisposedException(nameof(ClosingReadStream)));
            }

            base.Dispose(disposing);
        }
    }
}
