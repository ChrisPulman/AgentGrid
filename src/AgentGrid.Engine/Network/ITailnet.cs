// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Network;

/// <summary>Sets up the private network that connects computers wherever they are.</summary>
internal interface ITailnet
{
    /// <summary>Gets a value indicating whether it can be installed without a terminal.</summary>
    bool CanInstall { get; }

    /// <summary>Gets a value indicating whether this user can connect the computer without a terminal.</summary>
    bool CanConnect { get; }

    /// <summary>Reads the state.</summary>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>The state.</returns>
    Task<TailnetStatus> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Installs the network's program.</summary>
    /// <param name="cancellationToken">Stops the installer.</param>
    /// <returns>A task that ends with the installer.</returns>
    /// <exception cref="IOException">It did not work.</exception>
    Task InstallAsync(CancellationToken cancellationToken);

    /// <summary>Connects this computer. The user signs in on a web page.</summary>
    /// <param name="showLink">Receives the address of the page.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>A task that ends when this computer is connected.</returns>
    /// <exception cref="IOException">It did not work.</exception>
    Task ConnectAsync(Action<Uri> showLink, CancellationToken cancellationToken);
}
