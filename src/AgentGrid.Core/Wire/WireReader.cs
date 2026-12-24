// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Text;

namespace AgentGrid.Core.Wire;

/// <summary>Reads a payload in place and rejects one that is cut short or malformed.</summary>
/// <param name="payload">The payload to read.</param>
internal ref struct WireReader(ReadOnlySpan<byte> payload)
{
    /// <summary>The bits a variable-length integer stores in each byte.</summary>
    private const int VarintBits = 7;

    /// <summary>The mask for the value bits of a byte.</summary>
    private const uint VarintMask = 0x7F;

    /// <summary>The bits in the largest variable-length integer.</summary>
    private const int MaxVarintBits = 35;

    /// <summary>The size of a serialized identifier.</summary>
    private const int GuidSize = 16;

    /// <summary>The bytes not read yet.</summary>
    private ReadOnlySpan<byte> _rest = payload;

    /// <summary>Gets a value indicating whether something is left. Older versions send less.</summary>
    public readonly bool HasMore => !_rest.IsEmpty;

    /// <summary>Reads an unsigned number.</summary>
    /// <returns>The number.</returns>
    /// <exception cref="InvalidDataException">The number is longer than 32 bits.</exception>
    internal uint ReadVarint()
    {
        var value = 0U;
        for (var shift = 0; shift < MaxVarintBits; shift += VarintBits)
        {
            var next = Take(1)[0];
            value |= (next & VarintMask) << shift;
            if (next <= VarintMask)
            {
                return value;
            }
        }

        throw new InvalidDataException("A number in the message is too long.");
    }

    /// <summary>Reads a count and checks that the payload could hold that many items.</summary>
    /// <returns>The count.</returns>
    /// <exception cref="InvalidDataException">The count is larger than the remaining payload.</exception>
    internal int ReadCount()
    {
        var value = ReadVarint();
        return value <= (uint)_rest.Length
            ? (int)value
            : throw new InvalidDataException("A length in the message runs past its end.");
    }

    /// <summary>Reads a non-negative number.</summary>
    /// <returns>The number.</returns>
    internal int ReadNumber() => (int)Math.Min(ReadVarint(), int.MaxValue);

    /// <summary>Reads a flag.</summary>
    /// <returns>The flag.</returns>
    internal bool ReadBoolean() => ReadVarint() != 0;

    /// <summary>Reads a 64-bit number.</summary>
    /// <returns>The number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian(Take(sizeof(long)));

    /// <summary>Reads an identifier.</summary>
    /// <returns>The identifier.</returns>
    internal Guid ReadGuid() => new(Take(GuidSize));

    /// <summary>Reads everything that is left.</summary>
    /// <returns>The bytes.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ReadOnlySpan<byte> ReadRest() => Take(_rest.Length);

    /// <summary>Reads text without decoding it.</summary>
    /// <returns>The UTF-8 text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ReadOnlySpan<byte> ReadUtf8() => Take(ReadCount());

    /// <summary>Reads text.</summary>
    /// <returns>The text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal string ReadString() => Encoding.UTF8.GetString(ReadUtf8());

    /// <summary>Takes bytes from the front.</summary>
    /// <param name="count">The number of bytes.</param>
    /// <returns>The bytes.</returns>
    /// <exception cref="InvalidDataException">The payload is too short.</exception>
    private ReadOnlySpan<byte> Take(int count)
    {
        if (_rest.Length < count)
        {
            throw new InvalidDataException("The message ends too soon.");
        }

        var taken = _rest[..count];
        _rest = _rest[count..];
        return taken;
    }
}
