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

    /// <summary>Checks whether agents have the rights of an administrator on this computer.</summary>
    /// <returns>Whether they have.</returns>
    Task<bool> HasRightsAsync();

    /// <summary>Gives agents the rights of an administrator, or takes them back.</summary>
    /// <param name="isOn">Whether they get them.</param>
    /// <returns>What happened, in words.</returns>
    Task<string> SetRightsAsync(bool isOn);

    /// <summary>Checks whether the Windows service stays outside the interactive desktop.</summary>
    /// <returns>Whether the service runs headlessly.</returns>
    Task<bool> IsHeadlessAsync();

    /// <summary>Changes session mode independently of agent privileges.</summary>
    /// <param name="isOn">Whether to stay in the service session.</param>
    /// <returns>Service feedback.</returns>
    Task<string> SetHeadlessAsync(bool isOn);
}
