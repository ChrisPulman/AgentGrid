// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace AgentGrid.Engine.Network;

/// <summary>Is a part of the local network: this computer's address there and how many addresses belong to it.</summary>
/// <param name="Own">The address of this computer as a number.</param>
/// <param name="Prefix">The bits that all addresses share.</param>
internal readonly record struct LocalRange(uint Own, int Prefix)
{
    /// <summary>The bits that the addresses of a large network share at least. Only the neighbors with the most similar addresses are asked there.</summary>
    private const int LargestPrefix = 22;

    /// <summary>The bits that the most similar addresses share.</summary>
    private const int UsualPrefix = 24;

    /// <summary>The bits of an address.</summary>
    private const int NumberBits = 32;

    /// <summary>Gets the address of this computer.</summary>
    public IPAddress OwnAddress => ToAddress(Own);

    /// <summary>Gets the bits that are the same for the whole range.</summary>
    private uint Mask => uint.MaxValue << (NumberBits - Prefix);

    /// <summary>Creates a range.</summary>
    /// <param name="own">The address of this computer.</param>
    /// <param name="prefix">The bits that all addresses of the network share.</param>
    /// <returns>The range, or <see langword="null"/> when nobody else is in it.</returns>
    internal static LocalRange? Create(IPAddress own, int prefix) =>
        prefix is > 0 and < NumberBits - 1 && TryRead(own, out var number) ? new(number, prefix) : null;

    /// <summary>Checks whether an address belongs to the network.</summary>
    /// <param name="address">The address.</param>
    /// <returns>Whether it does.</returns>
    internal bool Contains(IPAddress address) => TryRead(address, out var number) && ((number ^ Own) & Mask) == 0;

    /// <summary>Checks whether the network is one of those that everybody may use at home or at work.</summary>
    /// <returns>Whether it is.</returns>
    internal bool IsLocal()
    {
        const uint Large = 10U << 24;
        const uint Medium = (172U << 24) | (16U << 16);
        const uint Small = (192U << 24) | (168U << 16);
        return (Own & 0xFF00_0000) == Large || (Own & 0xFFF0_0000) == Medium || (Own & 0xFFFF_0000) == Small;
    }

    /// <summary>Lists the addresses to ask.</summary>
    /// <returns>The addresses without the first and the last one, which belong to nobody.</returns>
    internal List<IPAddress> ListAddresses()
    {
        var asked = Prefix < LargestPrefix ? this with { Prefix = UsualPrefix } : this;
        var first = asked.Own & asked.Mask;
        List<IPAddress> addresses = [];
        for (var number = first + 1; number < (first | ~asked.Mask); number++)
        {
            addresses.Add(ToAddress(number));
        }

        return addresses;
    }

    /// <summary>Writes a number as an address.</summary>
    /// <param name="number">The number.</param>
    /// <returns>The address.</returns>
    private static IPAddress ToAddress(uint number)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, number);
        return new(bytes);
    }

    /// <summary>Reads an address as a number.</summary>
    /// <param name="address">The address.</param>
    /// <param name="number">The number.</param>
    /// <returns>Whether it is an address with four parts.</returns>
    private static bool TryRead(IPAddress address, out uint number)
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        var isRead = address.AddressFamily == AddressFamily.InterNetwork && address.TryWriteBytes(bytes, out _);
        number = isRead ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : 0;
        return isRead;
    }
}
