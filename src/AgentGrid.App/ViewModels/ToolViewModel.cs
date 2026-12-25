// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a skill or an MCP server that the user can ask for.</summary>
/// <param name="name">The name.</param>
/// <param name="isServer">Whether it is an MCP server.</param>
/// <param name="onChanged">Runs when the user picks it or not.</param>
internal sealed class ToolViewModel(string name, bool isServer, Action onChanged) : ViewModel
{
    /// <summary>Gets the name.</summary>
    public string Name => name;

    /// <summary>Gets the names of the nodes that have it.</summary>
    public List<string> Nodes { get; } = [];

    /// <summary>Gets what it is and who has it.</summary>
    public string Detail => $"{(isServer ? "MCP server" : "Skill")} of {string.Join(", ", Nodes)}";

    /// <summary>Gets or sets a value indicating whether the user asks for it.</summary>
    public bool IsPicked
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                onChanged();
            }
        }
    }

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => $"{Name}, {Detail}";

    /// <summary>Stops asking for it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Drop() => IsPicked = false;
}
