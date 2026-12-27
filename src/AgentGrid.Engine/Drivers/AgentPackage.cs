// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Holds how the maker of an agent wants it to be installed.</summary>
/// <param name="Kind">The agent product.</param>
/// <param name="Name">The name to show.</param>
/// <param name="Page">Where the maker explains it.</param>
/// <param name="SignIn">How to sign in after the installation.</param>
/// <param name="WingetId">The identifier in the package manager of Windows, or an empty string when the maker does not publish there.</param>
/// <param name="WindowsScript">The address of the maker's script for Windows. It is only used when there is no package.</param>
/// <param name="UnixScript">The address of the maker's script for Linux and macOS.</param>
internal sealed record AgentPackage(
    AgentKind Kind,
    string Name,
    string Page,
    string SignIn,
    string WingetId,
    string WindowsScript,
    string UnixScript)
{
    /// <summary>Gets the name of the package for npm, or an empty string when the maker does not publish there.</summary>
    public string NpmName { get; init; } = string.Empty;

    /// <summary>Gets the address at which the maker says what the newest version is, or an empty string for an agent that always updates itself.</summary>
    public string LatestPage { get; init; } = string.Empty;

    /// <summary>Gets the word that makes the agent update itself.</summary>
    public string UpdateWord { get; init; } = "update";

    /// <summary>Gets a value indicating whether this system has a way to install the agent.</summary>
    public bool CanInstall => OperatingSystem.IsWindows() ? WingetId.Length + WindowsScript.Length > 0 : UnixScript.Length > 0;
}
