// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Decides what starts together with this computer.</summary>
internal interface IStartup
{
    /// <summary>Gets or sets a value indicating whether AgentGrid opens when the user signs in.</summary>
    /// <exception cref="IOException">The choice cannot be saved.</exception>
    /// <exception cref="UnauthorizedAccessException">The user may not change it.</exception>
    bool OpensAtSignIn { get; set; }

    /// <summary>Checks whether the node starts when this computer starts.</summary>
    /// <returns>Whether it does.</returns>
    Task<bool> IsNodeOnAsync();

    /// <summary>Lets the node start with this computer, or stops that.</summary>
    /// <param name="isOn">Whether it starts.</param>
    /// <returns>What happened, in words.</returns>
    Task<string> SetNodeAsync(bool isOn);
}
