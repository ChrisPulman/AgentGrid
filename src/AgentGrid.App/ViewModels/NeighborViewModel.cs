// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a computer that was found in the local network.</summary>
/// <param name="neighbor">The computer.</param>
/// <param name="state">What is known about it already, or an empty string when it can be added.</param>
internal sealed class NeighborViewModel(Neighbor neighbor, string state)
{
    /// <summary>Gets the computer.</summary>
    public Neighbor Neighbor => neighbor;

    /// <summary>Gets its name.</summary>
    public string Name => neighbor.TakesShortCodes ? neighbor.Name : $"Computer at {neighbor.Address}";

    /// <summary>Gets where it is.</summary>
    public string Place => neighbor.Platform.Length > 0 ? $"{neighbor.Address}, {neighbor.Platform}" : $"{neighbor.Address}, an older version of AgentGrid";

    /// <summary>Gets what is known about it.</summary>
    public string State => state;

    /// <summary>Gets a value indicating whether it can be added.</summary>
    public bool CanAdd => state.Length == 0;

    /// <summary>Describes it for a screen reader.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => $"{Name}, {Place}";
}
