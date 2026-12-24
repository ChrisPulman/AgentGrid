// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.IO.Compression;
using System.Runtime.CompilerServices;

namespace AgentGrid.Core.Wire;

/// <summary>Batches and compresses outgoing frames: writers fill one buffer while the other is on the wire.</summary>
/// <param name="stream">The stream to write.</param>
internal sealed class FrameSender(Stream stream) : IDisposable
{
    /// <summary>The power of two of the bytes that later frames can refer to. More would need more memory for each link.</summary>
    internal const int WindowSize = 17;

    /// <summary>How hard to compress. More saves little on short messages.</summary>
    private const int Quality = 3;

    /// <summary>The room to offer the encoder at a time.</summary>
    private const int Room = 16 * 1024;

    /// <summary>How long streamed text is gathered, so that a few words do not need a packet of their own.</summary>
    private static readonly TimeSpan GatherTime = TimeSpan.FromMilliseconds(40);

    /// <summary>Compresses the batches. Each batch can refer to the ones before it.</summary>
    private readonly ZstandardEncoder _encoder = new(Quality, WindowSize);

    /// <summary>The compressed batch.</summary>
    private readonly FrameBuffer _packed = new();

    /// <summary>Guards the pending buffer.</summary>
    private readonly Lock _gate = new();

    /// <summary>Wakes the send loop.</summary>
    private readonly SemaphoreSlim _wake = new(0, 1);

    /// <summary>Ends the gathering.</summary>
    private readonly SemaphoreSlim _hurry = new(0, 1);

    /// <summary>The buffer that writers fill.</summary>
    private FrameBuffer _pending = new();

    /// <summary>The buffer that is being sent.</summary>
    private FrameBuffer _sending = new();

    /// <summary>Whether the link can no longer be used.</summary>
    private bool _closed;

    /// <summary>Whether the send loop has been woken for the pending batch.</summary>
    private bool _isAwake;

    /// <summary>Whether the pending batch must not wait.</summary>
    private bool _isUrgent;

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
        _packed.Dispose();
        _encoder.Dispose();
        _wake.Dispose();
        _hurry.Dispose();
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
            Wake(kind);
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
            Wake((MessageKind)frames[ProtocolLimits.HeaderSize - 1]);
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
            _ = await _hurry.WaitAsync(GatherTime, cancellationToken).ConfigureAwait(false);
            Swap();
            Pack();
            await stream.WriteAsync(_packed.Written, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            _packed.Clear();
        }
    }

    /// <summary>Hands the filled buffer to the send loop.</summary>
    private void Swap()
    {
        lock (_gate)
        {
            // Something urgent can come right after the gathering.
            _ = _hurry.Wait(0);
            _isAwake = false;
            _isUrgent = false;
            (_pending, _sending) = (_sending, _pending);
        }
    }

    /// <summary>Compresses the batch and makes sure that the peer can read all of it.</summary>
    private void Pack()
    {
        var rest = _sending.WrittenSpan;
        while (!rest.IsEmpty)
        {
            _ = _encoder.Compress(rest, _packed.Reserve(Room), out var consumed, out var written, isFinalBlock: false);
            _packed.Advance(written);
            rest = rest[consumed..];
        }

        OperationStatus status;
        do
        {
            status = _encoder.Flush(_packed.Reserve(Room), out var written);
            _packed.Advance(written);
        }
        while (status == OperationStatus.DestinationTooSmall);

        _sending.Clear();
    }

    /// <summary>Wakes the send loop once per batch, or breaks the link when the peer has fallen too far behind.</summary>
    /// <param name="kind">What was written.</param>
    private void Wake(MessageKind kind)
    {
        if (_pending.Length > ProtocolLimits.MaxBacklog)
        {
            _pending.Clear();
            stream.Dispose();
        }

        if (!_isAwake)
        {
            _isAwake = true;
            _ = _wake.Release();
        }

        if (_isUrgent || kind is MessageKind.RunText or MessageKind.RunProgress or MessageKind.RunUsage or MessageKind.Status)
        {
            return;
        }

        _isUrgent = true;
        _ = _hurry.Release();
    }
}
