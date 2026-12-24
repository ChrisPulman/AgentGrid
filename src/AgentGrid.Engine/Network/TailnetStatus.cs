// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Network;

/// <summary>Describes this computer in the private network.</summary>
/// <param name="State">How far it is.</param>
/// <param name="Name">Its full name there, or an empty string.</param>
/// <param name="Address">Its address there, which never changes, or an empty string.</param>
/// <param name="ExpiresAt">When the computer has to sign in again, or the default value for never.</param>
internal sealed record TailnetStatus(TailnetState State, string Name, string Address, DateTimeOffset ExpiresAt)
{
    /// <summary>Describes the state in words.</summary>
    /// <returns>One or two sentences.</returns>
    internal string Describe() => State switch
    {
        TailnetState.Missing => "Tailscale is not installed on this computer.",
        TailnetState.Stopped => "Tailscale is installed, but it does not run. Start it, or restart this computer.",
        TailnetState.Disconnected => "Tailscale is installed, but this computer is not signed in.",
        TailnetState.WaitsForApproval => "This computer waits until an administrator of your Tailscale network approves it.",
        _ when ExpiresAt == default => $"Connected as {Name}, {Address}.",
        _ => $"Connected as {Name}, {Address}. The sign-in ends on {ExpiresAt.ToLocalTime():d}. Turn off key expiry for this computer on the Machines page of Tailscale to keep it connected.",
    };
}
