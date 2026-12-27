// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Hosting;

/// <summary>Finds the addresses other machines can use to reach this one.</summary>
internal static class HostAddresses
{
    /// <summary>The first number of every address in the network of Tailscale.</summary>
    private const int PrivateStart = 100;

    /// <summary>The bits of the second number that all these addresses share.</summary>
    private const int PrivateMask = 0b1100_0000;

    /// <summary>The value of these bits.</summary>
    private const int PrivateBits = 0b0100_0000;

    /// <summary>The first number of an address that a machine has given itself, because no router did.</summary>
    private const int UnmanagedStart = 169;

    /// <summary>The second number of such an address.</summary>
    private const int UnmanagedNext = 254;

    /// <summary>The place of names in the list. They still work after a router has given this machine another number.</summary>
    private const int NameRank = 1;

    /// <summary>The place of a network without a way out.</summary>
    private const int InnerRank = 2;

    /// <summary>The place of an address that nobody has assigned.</summary>
    private const int UnmanagedRank = 3;

    /// <summary>The bits of an address.</summary>
    private const int NumberBits = 32;

    /// <summary>Checks whether a connection comes over the network of Tailscale or from this machine.</summary>
    /// <param name="address">The address of this machine that the peer has called.</param>
    /// <returns>Whether it does.</returns>
    internal static bool IsPrivate(IPAddress address)
    {
        Span<byte> numbers = stackalloc byte[sizeof(int)];
        return IPAddress.IsLoopback(address)
            || (address.AddressFamily == AddressFamily.InterNetwork
                && address.TryWriteBytes(numbers, out _)
                && numbers[0] == PrivateStart
                && (numbers[1] & PrivateMask) == PrivateBits);
    }

    /// <summary>Checks whether this machine has an address at the moment. A laptop loses the ones of the office on its way home.</summary>
    /// <param name="address">The address.</param>
    /// <returns>Whether a program can listen on it.</returns>
    internal static bool IsHere(IPAddress address)
    {
        using var probe = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            probe.Bind(new IPEndPoint(address, 0));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>Finds the address that a chosen one stands for now. A router can give this machine another one in the same network.</summary>
    /// <param name="chosen">The address that the owner has chosen.</param>
    /// <returns>The chosen address, or the new one when the machine has lost it and is still in that network.</returns>
    internal static string Locate(string chosen)
    {
        var isLost = IPAddress.TryParse(chosen, out var address) && !address.Equals(IPAddress.Any) && !IPAddress.IsLoopback(address) && !IsHere(address);
        return isLost ? FindSuccessor(address!, LocalNetwork.ListRanges()) ?? chosen : chosen;
    }

    /// <summary>Finds the address that a machine has instead of a lost one.</summary>
    /// <param name="lost">The lost address.</param>
    /// <param name="ranges">The networks of the machine.</param>
    /// <returns>The address, or <see langword="null"/> when the machine is in other networks now.</returns>
    internal static string? FindSuccessor(IPAddress lost, List<LocalRange> ranges)
    {
        foreach (var range in ranges)
        {
            if (range.Contains(lost))
            {
                return range.OwnAddress.ToString();
            }
        }

        return null;
    }

    /// <summary>Finds the address of this machine in the network of Tailscale. It stays the same.</summary>
    /// <returns>The address, or an empty string when the machine is not connected.</returns>
    internal static string FindPrivate()
    {
        var addresses = Find(NodeSettings.AnyAddress, isPrivate: true);
        return addresses.Length > 0 ? addresses[0] : string.Empty;
    }

    /// <summary>Lists the addresses for a pairing code.</summary>
    /// <param name="listening">The address the host listens on.</param>
    /// <param name="isPrivate">Whether the host only accepts the network of Tailscale.</param>
    /// <returns>The addresses. The most likely one comes first.</returns>
    internal static string[] FindForPairing(string listening, bool isPrivate)
    {
        var all = Find(listening, isPrivate);
        return all.Length > 0 ? all : [isPrivate ? Environment.MachineName : NodeSettings.LoopbackAddress];
    }

    /// <summary>Finds the local network that this machine reaches the others through.</summary>
    /// <returns>The network, such as 192.168.1.0/24, or an empty string.</returns>
    internal static string FindNetwork()
    {
        Span<byte> numbers = stackalloc byte[sizeof(uint)];
        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            var properties = network.GetIPProperties();
            foreach (var item in properties.UnicastAddresses)
            {
                var isUseful = network.OperationalStatus == OperationalStatus.Up && properties.GatewayAddresses.Count > 0 && item.PrefixLength > 0;
                if (!isUseful || item.Address.AddressFamily != AddressFamily.InterNetwork || !item.Address.TryWriteBytes(numbers, out _))
                {
                    continue;
                }

                var mask = uint.MaxValue << (NumberBits - item.PrefixLength);
                BinaryPrimitives.WriteUInt32BigEndian(numbers, BinaryPrimitives.ReadUInt32BigEndian(numbers) & mask);
                return $"{new IPAddress(numbers)}/{item.PrefixLength}";
            }
        }

        return string.Empty;
    }

    /// <summary>Lists the addresses.</summary>
    /// <param name="listening">The address the host listens on.</param>
    /// <param name="isPrivate">Whether to list only those of the network of Tailscale.</param>
    /// <returns>The addresses, the most likely ones first. Empty when the host only accepts its own machine.</returns>
    internal static string[] Find(string listening, bool isPrivate)
    {
        var address = IPAddress.Parse(listening);
        if (IPAddress.IsLoopback(address))
        {
            return [];
        }

        var name = Dns.GetHostName();
        string[] names = name.Contains('.') ? [name] : [name, $"{name}.local"];
        if (!address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any))
        {
            return [listening, .. names];
        }

        List<(int Rank, string Address)> found = [];
        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (network.OperationalStatus == OperationalStatus.Up && network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            {
                AddAddresses(found, network);
            }
        }

        if (isPrivate)
        {
            _ = found.RemoveAll(static item => !IsPrivate(IPAddress.Parse(item.Address)));
        }
        else
        {
            found.AddRange(Array.ConvertAll(names, static item => (NameRank, item)));
        }

        // The order of the networks can change, and the list must not look different then.
        found.Sort(static (left, right) => (left.Rank, left.Address).CompareTo((right.Rank, right.Address)));
        return [.. found.ConvertAll(static item => item.Address)];
    }

    /// <summary>Finds the addresses programs on this machine use.</summary>
    /// <param name="listening">The address the host listens on. While this machine does not have it, the host listens for this machine only.</param>
    /// <returns>The addresses. The most likely one comes first.</returns>
    internal static string[] FindOwn(string listening)
    {
        var address = IPAddress.Parse(listening);
        return address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.Loopback)
            ? [NodeSettings.LoopbackAddress]
            : [Locate(listening), NodeSettings.LoopbackAddress];
    }

    /// <summary>Says how likely other machines reach an address. A network without a way out often only leads to the virtual machines on this one.</summary>
    /// <param name="address">The address.</param>
    /// <param name="hasGateway">Whether its network has a way out.</param>
    /// <returns>The place in the list.</returns>
    private static int Rate(IPAddress address, bool hasGateway)
    {
        if (hasGateway || IsPrivate(address))
        {
            return 0;
        }

        Span<byte> numbers = stackalloc byte[sizeof(uint)];
        _ = address.TryWriteBytes(numbers, out _);
        return (numbers[0], numbers[1]) == (UnmanagedStart, UnmanagedNext) ? UnmanagedRank : InnerRank;
    }

    /// <summary>Adds the addresses of a network.</summary>
    /// <param name="found">The addresses.</param>
    /// <param name="network">The network.</param>
    private static void AddAddresses(List<(int Rank, string Address)> found, NetworkInterface network)
    {
        var properties = network.GetIPProperties();
        foreach (var item in properties.UnicastAddresses)
        {
            if (item.Address.AddressFamily == AddressFamily.InterNetwork)
            {
                found.Add((Rate(item.Address, properties.GatewayAddresses.Count > 0), item.Address.ToString()));
            }
        }
    }
}
