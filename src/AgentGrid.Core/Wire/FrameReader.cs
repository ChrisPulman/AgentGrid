// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;

namespace AgentGrid.Core.Wire;

/// <summary>Unpacks frames from a compressed stream into one reused buffer.</summary>
/// <param name="stream">The stream to read.</param>
internal sealed class FrameReader(Stream stream) : IDisposable
{
    /// <summary>The capacity the buffers start with.</summary>
    private const int InitialCapacity = 16 * 1024;

    /// <summary>Unpacks what arrives.</summary>
    private readonly ZstandardDecoder _decoder = new(FrameSender.WindowSize);

    /// <summary>What arrived and is still packed.</summary>
    private byte[] _packed = ArrayPool<byte>.Shared.Rent(InitialCapacity);

    /// <summary>The packed bytes that wait to be unpacked.</summary>
    private ReadOnlyMemory<byte> _arrived;

    /// <summary>The unpacked frames.</summary>
    private byte[] _bytes = ArrayPool<byte>.Shared.Rent(InitialCapacity);

    /// <summary>The start of the unread bytes.</summary>
    private int _start;

    /// <summary>The end of the unread bytes.</summary>
    private int _end;

    /// <summary>The size of the current payload.</summary>
    private int _size;

    /// <summary>Gets the kind of the current frame.</summary>
    public MessageKind Kind { get; private set; }

    /// <summary>Gets the current payload, which is valid until the next read.</summary>
    public ReadOnlySpan<byte> Payload => _bytes.AsSpan(_start - _size, _size);

    /// <summary>Gets or sets what ends the connection when nothing at all arrives for too long. A large frame on a slow link counts as a sign of life.</summary>
    public CancellationTokenSource? Watch { get; set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_bytes.Length == 0)
        {
            return;
        }

        _decoder.Dispose();
        ArrayPool<byte>.Shared.Return(_packed);
        ArrayPool<byte>.Shared.Return(_bytes);
        _packed = [];
        _bytes = [];
    }

    /// <summary>Reads the next frame.</summary>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns><see langword="false"/> when the peer closed the stream.</returns>
    /// <exception cref="InvalidDataException">The frame is damaged or larger than allowed.</exception>
    internal async ValueTask<bool> ReadAsync(CancellationToken cancellationToken)
    {
        if (!await FillAsync(ProtocolLimits.HeaderSize, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var size = BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(_start));
        if ((uint)size > ProtocolLimits.MaxPayload)
        {
            throw new InvalidDataException("The peer sent a message that is too large.");
        }

        if (!await FillAsync(ProtocolLimits.HeaderSize + size, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        Kind = (MessageKind)_bytes[_start + sizeof(int)];
        _size = size;
        _start += ProtocolLimits.HeaderSize + size;
        return true;
    }

    /// <summary>Unpacks until enough bytes are ready.</summary>
    /// <param name="needed">The number of unread bytes needed.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns><see langword="false"/> when the stream ended first.</returns>
    private async ValueTask<bool> FillAsync(int needed, CancellationToken cancellationToken)
    {
        MakeRoom(needed);
        while (_end - _start < needed)
        {
            if (Unpack())
            {
                continue;
            }

            var read = await stream.ReadAsync(_packed, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            _arrived = _packed.AsMemory(0, read);
            Watch?.CancelAfter(ProtocolLimits.SilenceLimit);
        }

        return true;
    }

    /// <summary>Unpacks what has arrived, as far as there is room.</summary>
    /// <returns>Whether there are new bytes.</returns>
    /// <exception cref="InvalidDataException">The bytes are damaged.</exception>
    private bool Unpack()
    {
        // The decoder can hold more than it has given, so it is asked even when nothing new has arrived.
        var status = _decoder.Decompress(_arrived.Span, _bytes.AsSpan(_end), out var consumed, out var written);
        if (status == OperationStatus.InvalidData)
        {
            throw new InvalidDataException("The peer sent a damaged message.");
        }

        _arrived = _arrived[consumed..];
        _end += written;
        return written > 0 || (consumed > 0 && !_arrived.IsEmpty);
    }

    /// <summary>Moves or enlarges the buffer so that the needed bytes fit after the start.</summary>
    /// <param name="needed">The number of bytes that must fit.</param>
    private void MakeRoom(int needed)
    {
        if (_bytes.Length - _start >= needed)
        {
            return;
        }

        var unread = _bytes.AsSpan(_start, _end - _start);
        if (_bytes.Length >= needed)
        {
            unread.CopyTo(_bytes);
        }
        else
        {
            var larger = ArrayPool<byte>.Shared.Rent(needed);
            unread.CopyTo(larger);
            ArrayPool<byte>.Shared.Return(_bytes);
            _bytes = larger;
        }

        _end -= _start;
        _start = 0;
    }
}
