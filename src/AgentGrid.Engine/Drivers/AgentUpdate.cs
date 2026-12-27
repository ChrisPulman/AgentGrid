// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;

namespace AgentGrid.Engine.Drivers;

/// <summary>Describes a newer version of an installed agent.</summary>
/// <param name="Version">The version, or an empty string when there is none or nobody knows.</param>
/// <param name="Command">The command that installs it, or an empty string when AgentGrid cannot do that.</param>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct AgentUpdate(string Version, string Command)
{
    /// <summary>Gets the state of an agent without a known newer version.</summary>
    public static AgentUpdate None => new(string.Empty, string.Empty);

    /// <summary>Gets the program that installs it, or an empty string.</summary>
    public string Program { get; init; } = string.Empty;

    /// <summary>Gets the arguments of that program with spaces between them. None of them has a space itself.</summary>
    public string Arguments { get; init; } = string.Empty;
}
