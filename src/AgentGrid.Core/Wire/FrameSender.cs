// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Core.Wire;

/// <summary>Batches outgoing frames: writers fill one buffer while the other is on the wire.</summary>
/// <param name="stream">The stream to write.</param>
internal sealed class FrameSender(Stream stream) : IDisposable
{
    /// <summary>Guards the pending buffer.</summary>
    private readonly Lock _gate = new();

    /// <summary>Wakes the send loop.</summary>
    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>The buffer that writers fill.</summary>
    private FrameBuffer _pending = new();

    /// <summary>The buffer that is being sent.</summary>
    private FrameBuffer _sending = new();

    /// <summary>Whether the link can no longer be used.</summary>
    private bool _closed;

    /// <summary>One once the send loop has been woken for the pending batch.</summary>
    private int _woken;

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            _pending.Dispose();
        }

        _sending.Dispose();
        _wake.Dispose();
    }

    /// <summary>Writes a frame.</summary>
    /// <typeparam name="TState">The type of the content.</typeparam>
    /// <param name="kind">The message kind.</param>
    /// <param name="state">The content.</param>
    /// <param name="write">Writes the content.</param>
    internal void Send<TState>(MessageKind kind, TState state, Action<FrameBuffer, TState> write)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            var start = _pending.BeginFrame(kind);
            write(_pending, state);
            _pending.EndFrame(start);
            Wake();
        }
    }

    /// <summary>Writes a frame that has no content.</summary>
    /// <param name="kind">The message kind.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Send(MessageKind kind) => Send(kind, 0, static (_, _) => { });

    /// <summary>Writes frames that are already encoded.</summary>
    /// <param name="frames">The encoded frames.</param>
    internal void SendEncoded(ReadOnlySpan<byte> frames)
    {
        lock (_gate)
        {
            if (_closed || frames.IsEmpty)
            {
                return;
            }

            _pending.WriteRaw(frames);
            Wake();
        }
    }

    /// <summary>Sends pending frames until cancelled or the link breaks.</summary>
    /// <param name="cancellationToken">Stops the loop.</param>
    /// <returns>A task that ends with the link.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await _wake.WaitAsync(cancellationToken).ConfigureAwait(false);
            Swap();
            await stream.WriteAsync(_sending.Written, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            _sending.Clear();
        }
    }

    /// <summary>Hands the filled buffer to the send loop.</summary>
    private void Swap()
    {
        lock (_gate)
        {
            _ = Interlocked.Exchange(ref _woken, 0);
            (_pending, _sending) = (_sending, _pending);
        }
    }

    /// <summary>Wakes the send loop once per batch, or breaks the link when the peer has fallen too far behind.</summary>
    private void Wake()
    {
        if (_pending.Length > ProtocolLimits.MaxBacklog)
        {
            _pending.Clear();
            stream.Dispose();
        }

        if (Interlocked.Exchange(ref _woken, 1) == 0)
        {
            _ = _wake.Release();
        }
    }
}
