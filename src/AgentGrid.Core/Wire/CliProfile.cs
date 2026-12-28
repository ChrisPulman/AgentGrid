// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Wire;

/// <summary>Describes a terminal-only program without provider credentials.</summary>
/// <param name="Name">Display name.</param>
/// <param name="Executable">Executable on the target computer.</param>
/// <param name="Arguments">Separate literal arguments.</param>
internal sealed record CliProfile(string Name, string Executable, string[] Arguments)
{
    /// <inheritdoc/>
    public override string ToString() => Name;
}
