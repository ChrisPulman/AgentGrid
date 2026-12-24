// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;

namespace AgentGrid.Core.Wire;

/// <summary>Builds frames in one pooled array that grows as needed and is reused between sends.</summary>
internal sealed class FrameBuffer : IDisposable
{
    /// <summary>The capacity a new buffer starts with.</summary>
    private const int InitialCapacity = 4096;

    /// <summary>The bits a variable-length integer stores in each byte.</summary>
    private const int VarintBits = 7;

    /// <summary>The flag that says another byte follows.</summary>
    private const uint VarintContinue = 0x80;

    /// <summary>The most bytes a 32-bit variable-length integer needs.</summary>
    private const int MaxVarintSize = 5;

    /// <summary>The size of a serialized identifier.</summary>
    private const int GuidSize = 16;

    /// <summary>How much larger each new array is.</summary>
    private const int Growth = 2;

    /// <summary>The pooled storage.</summary>
    private byte[] _bytes = ArrayPool<byte>.Shared.Rent(InitialCapacity);

    /// <summary>Gets the number of bytes written.</summary>
    public int Length { get; private set; }

    /// <summary>Gets the bytes written.</summary>
    public ReadOnlyMemory<byte> Written => _bytes.AsMemory(0, Length);

    /// <summary>Gets the bytes written as a span.</summary>
    public ReadOnlySpan<byte> WrittenSpan => _bytes.AsSpan(0, Length);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_bytes.Length == 0)
        {
            return;
        }

        ArrayPool<byte>.Shared.Return(_bytes);
        _bytes = [];
        Length = 0;
    }

    /// <summary>Counts bytes that were written into the reserved room.</summary>
    /// <param name="count">The number of bytes.</param>
    internal void Advance(int count) => Length += count;

    /// <summary>Forgets the content and keeps the storage.</summary>
    internal void Clear() => Length = 0;

    /// <summary>Starts a frame.</summary>
    /// <param name="kind">The message kind.</param>
    /// <returns>The position to hand to <see cref="EndFrame"/>.</returns>
    internal int BeginFrame(MessageKind kind)
    {
        var start = Length;
        var header = Reserve(ProtocolLimits.HeaderSize);
        header[^1] = (byte)kind;
        Length += ProtocolLimits.HeaderSize;
        return start;
    }

    /// <summary>Finishes a frame by filling in its length.</summary>
    /// <param name="start">The position returned by <see cref="BeginFrame"/>.</param>
    /// <exception cref="IOException">The frame is larger than the receiver accepts. It is taken out again.</exception>
    internal void EndFrame(int start)
    {
        var size = Length - start - ProtocolLimits.HeaderSize;
        if (size > ProtocolLimits.MaxPayload)
        {
            // The receiver would hang up, and the frame would be sent again over every new connection.
            Length = start;
            throw new IOException("This is more than one message can hold. Attach it as a file instead.");
        }

        BinaryPrimitives.WriteInt32LittleEndian(_bytes.AsSpan(start), size);
    }

    /// <summary>Appends bytes unchanged.</summary>
    /// <param name="value">The bytes.</param>
    internal void WriteRaw(ReadOnlySpan<byte> value)
    {
        value.CopyTo(Reserve(value.Length));
        Length += value.Length;
    }

    /// <summary>Appends an unsigned number using as few bytes as it needs.</summary>
    /// <param name="value">The number.</param>
    internal void WriteVarint(uint value)
    {
        var target = Reserve(MaxVarintSize);
        var index = 0;
        while (value >= VarintContinue)
        {
            target[index] = (byte)(value | VarintContinue);
            value >>= VarintBits;
            index++;
        }

        target[index] = (byte)value;
        Length += index + 1;
    }

    /// <summary>Appends a non-negative number.</summary>
    /// <param name="value">The number.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void WriteCount(int value) => WriteVarint((uint)value);

    /// <summary>Appends a flag.</summary>
    /// <param name="value">The flag.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void WriteBoolean(bool value) => WriteVarint(value ? 1U : 0U);

    /// <summary>Appends a 64-bit number.</summary>
    /// <param name="value">The number.</param>
    internal void WriteInt64(long value)
    {
        BinaryPrimitives.WriteInt64LittleEndian(Reserve(sizeof(long)), value);
        Length += sizeof(long);
    }

    /// <summary>Appends an identifier.</summary>
    /// <param name="value">The identifier.</param>
    internal void WriteGuid(Guid value)
    {
        _ = value.TryWriteBytes(Reserve(GuidSize));
        Length += GuidSize;
    }

    /// <summary>Appends text that is already encoded.</summary>
    /// <param name="value">The UTF-8 text.</param>
    internal void WriteUtf8(ReadOnlySpan<byte> value)
    {
        WriteCount(value.Length);
        WriteRaw(value);
    }

    /// <summary>Appends text.</summary>
    /// <param name="value">The text.</param>
    internal void WriteString(string value)
    {
        var size = Encoding.UTF8.GetByteCount(value);
        WriteCount(size);
        _ = Encoding.UTF8.GetBytes(value, Reserve(size));
        Length += size;
    }

    /// <summary>Removes bytes from the front.</summary>
    /// <param name="count">The number of bytes to remove.</param>
    internal void DropFront(int count)
    {
        _bytes.AsSpan(count, Length - count).CopyTo(_bytes);
        Length -= count;
    }

    /// <summary>Makes room after the written bytes.</summary>
    /// <param name="size">The number of bytes needed.</param>
    /// <returns>Exactly the requested room.</returns>
    internal Span<byte> Reserve(int size)
    {
        if (_bytes.Length - Length < size)
        {
            var larger = ArrayPool<byte>.Shared.Rent(Math.Max(_bytes.Length * Growth, Length + size));
            WrittenSpan.CopyTo(larger);
            ArrayPool<byte>.Shared.Return(_bytes);
            _bytes = larger;
        }

        return _bytes.AsSpan(Length, size);
    }
}
