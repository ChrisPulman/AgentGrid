// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Tells a master how far the private network of a host is.</summary>
/// <param name="State">How far it is.</param>
/// <param name="Name">The full name of the host there, or an empty string.</param>
/// <param name="Address">Its address there, or an empty string.</param>
/// <param name="ExpiresAt">When the host has to sign in again, or the default value for never.</param>
internal sealed record TailnetReport(TailnetState State, string Name, string Address, DateTimeOffset ExpiresAt)
{
    /// <summary>Gets a value indicating whether the network can be installed from here.</summary>
    public bool CanInstall { get; init; }

    /// <summary>Gets a value indicating whether the host can be connected from here.</summary>
    public bool CanConnect { get; init; }

    /// <summary>Gets a value indicating whether the host accepts connections at every address.</summary>
    public bool IsOpen { get; init; }

    /// <summary>Gets a value indicating whether the host waits for the sign-in.</summary>
    public bool IsWaiting { get; init; }

    /// <summary>Gets the page to sign in on, or an empty string.</summary>
    public string Link { get; init; } = string.Empty;

    /// <summary>Gets why the last sign-in did not work, or an empty string.</summary>
    public string Problem { get; init; } = string.Empty;
}
