// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.Services;

/// <summary>Knows whether other computers can reach the node of this one.</summary>
internal interface INetworkAccess
{
    /// <summary>Asks the firewall what it does with the node.</summary>
    /// <param name="settings">The settings of the node.</param>
    /// <param name="isEmbedded">Whether the node runs inside this program.</param>
    /// <returns>The answer.</returns>
    Task<FirewallStatus> ReadAsync(NodeSettings settings, bool isEmbedded);

    /// <summary>Opens the firewall for the node. The operating system asks the user first.</summary>
    /// <param name="port">The port.</param>
    /// <param name="isPublic">Whether to open it in a network that the operating system does not trust.</param>
    /// <returns>What happened, in words.</returns>
    Task<string> OpenAsync(int port, bool isPublic);

    /// <summary>Checks whether the node answers at the port that its pairing codes name.</summary>
    /// <param name="folder">The folder of the node.</param>
    /// <returns>What is wrong, or an empty string.</returns>
    Task<string> CheckNodeAsync(string folder);
}
