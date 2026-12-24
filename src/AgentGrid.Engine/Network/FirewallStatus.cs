// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Engine.Network;

/// <summary>Describes what the firewall of this computer does with other computers.</summary>
/// <param name="State">Whether it lets them through.</param>
/// <param name="IsPublic">Whether the operating system does not trust the network, as on a public Wi-Fi.</param>
/// <param name="Advice">What a person can do about it, or an empty string.</param>
internal sealed record FirewallStatus(FirewallState State, bool IsPublic, string Advice)
{
    /// <summary>When a network that Windows does not trust may be opened.</summary>
    private const string Caution = "Do that at home or at work, but not on a public Wi-Fi.";

    /// <summary>Gets a status without a firewall in the way.</summary>
    public static FirewallStatus Open { get; } = new(FirewallState.Open, IsPublic: false, string.Empty);

    /// <summary>Gets a status without an answer from a firewall.</summary>
    public static FirewallStatus Unknown { get; } = new(FirewallState.Unknown, IsPublic: false, string.Empty);

    /// <summary>Gets a value indicating whether AgentGrid can open the firewall after a question.</summary>
    public bool CanOpen => State == FirewallState.Closed;

    /// <summary>Describes a firewall that AgentGrid can open.</summary>
    /// <param name="port">The port of the node.</param>
    /// <param name="isPublic">Whether the network is not trusted.</param>
    /// <param name="isPartly">Whether this computer is also in a network that the firewall is open for.</param>
    /// <returns>The status.</returns>
    internal static FirewallStatus Closed(int port, bool isPublic, bool isPartly = false)
    {
        var offer = $"With your permission AgentGrid opens TCP port {port}";
        if (!isPublic)
        {
            return new(FirewallState.Closed, IsPublic: false, $"Windows Firewall blocks other computers. {offer} for private networks.");
        }

        var problem = isPartly
            ? "Computers in your private network can connect. Windows Firewall blocks those in another network of this computer, which Windows treats as public. If you need them:"
            : "Windows Firewall blocks other computers, because Windows treats this network as public.";
        return new(FirewallState.Closed, IsPublic: true, $"{problem} {offer} for computers in the same network only. {Caution}");
    }

    /// <summary>Describes a firewall that a person has to look at.</summary>
    /// <param name="advice">What to do.</param>
    /// <returns>The status.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static FirewallStatus Ask(string advice) => new(FirewallState.Unsure, IsPublic: false, advice);
}
