// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Network;

/// <summary>Connects a computer in the cloud of an agent's maker with the private network of its user.</summary>
internal interface ICloudNetwork
{
    /// <summary>Installs what is missing, starts it and connects the computer. That is safe to repeat.</summary>
    /// <param name="name">The name of the computer in the network.</param>
    /// <param name="output">Receives messages.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The state, and the sign-in page when the user has to open it.</returns>
    /// <exception cref="IOException">It did not work.</exception>
    Task<(TailnetStatus Status, string Link)> ConnectAsync(string name, TextWriter output, CancellationToken cancellationToken);
}
