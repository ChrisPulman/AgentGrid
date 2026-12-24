// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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

    /// <summary>Finds the address of this machine in the network of Tailscale. It stays the same.</summary>
    /// <returns>The address, or an empty string when the machine is not connected.</returns>
    internal static string FindPrivate()
    {
        var addresses = Find(NodeSettings.AnyAddress, isPrivate: true);
        return addresses.Length > 0 ? addresses[0] : string.Empty;
    }

    /// <summary>Lists the addresses.</summary>
    /// <param name="listening">The address the host listens on.</param>
    /// <param name="isPrivate">Whether to list only those of the network of Tailscale.</param>
    /// <returns>The addresses. Empty when the host only accepts its own machine.</returns>
    internal static string[] Find(string listening, bool isPrivate)
    {
        var address = IPAddress.Parse(listening);
        if (IPAddress.IsLoopback(address))
        {
            return [];
        }

        // The name still works after a router has given this machine another number.
        var name = Dns.GetHostName();
        string[] names = name.Contains('.') ? [name] : [name, $"{name}.local"];
        if (!address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any))
        {
            return [listening, .. names];
        }

        List<string> found = [];
        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (network.OperationalStatus == OperationalStatus.Up && network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            {
                AddAddresses(found, network);
            }
        }

        if (!isPrivate)
        {
            return [.. found, .. names];
        }

        _ = found.RemoveAll(static item => !IsPrivate(IPAddress.Parse(item)));
        return [.. found];
    }

    /// <summary>Finds the address programs on this machine use.</summary>
    /// <param name="listening">The address the host listens on.</param>
    /// <returns>The address.</returns>
    internal static string FindOwn(string listening)
    {
        var address = IPAddress.Parse(listening);
        return address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ? NodeSettings.LoopbackAddress : listening;
    }

    /// <summary>Adds the addresses of a network. Networks with a gateway come first, because virtual ones rarely have one.</summary>
    /// <param name="found">The addresses.</param>
    /// <param name="network">The network.</param>
    private static void AddAddresses(List<string> found, NetworkInterface network)
    {
        var properties = network.GetIPProperties();
        var hasGateway = properties.GatewayAddresses.Count > 0;
        foreach (var item in properties.UnicastAddresses)
        {
            if (item.Address.AddressFamily == AddressFamily.InterNetwork)
            {
                found.Insert(hasGateway ? 0 : found.Count, item.Address.ToString());
            }
        }
    }
}
