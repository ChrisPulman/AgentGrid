// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Is a skill or an MCP server in the list of a node.</summary>
/// <param name="Name">Its name.</param>
/// <param name="IsServer">Whether it is an MCP server.</param>
/// <param name="Description">What it is for, or an empty string.</param>
internal sealed record ToolEntry(string Name, bool IsServer, string Description)
{
    /// <summary>Gets what it is for, or that it does not say so.</summary>
    public string Detail => Description.Length > 0 ? Description : "No description";

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => IsServer ? $"{Name}, MCP server" : $"{Name}, {Detail}";

    /// <summary>Checks whether words appear in it.</summary>
    /// <param name="words">The words.</param>
    /// <returns>Whether they do.</returns>
    internal bool Matches(string words) => Name.Contains(words, StringComparison.OrdinalIgnoreCase) || Description.Contains(words, StringComparison.OrdinalIgnoreCase);
}
