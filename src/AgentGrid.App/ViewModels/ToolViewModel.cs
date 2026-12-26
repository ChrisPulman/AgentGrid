// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a skill or an MCP server that the user can ask for. It stands for every name that nodes have for it.</summary>
/// <param name="onChanged">Runs when the user picks it or drops it.</param>
internal sealed class ToolViewModel(Action onChanged) : ViewModel
{
    /// <summary>Whether a node has it as a skill.</summary>
    private bool _isSkill;

    /// <summary>Whether a node has it as an MCP server.</summary>
    private bool _isServer;

    /// <summary>Gets the shortest of its names. The one of a skill comes before that of a server.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>Gets every name that nodes have for it.</summary>
    public List<string> Names { get; } = [];

    /// <summary>Gets the names of the nodes that have it.</summary>
    public List<string> Nodes { get; } = [];

    /// <summary>Gets what it is and who has it.</summary>
    public string Detail => $"{Kind} of {string.Join(", ", Nodes)}";

    /// <summary>Gets what it is, who has it, and its other names.</summary>
    public string Tip => Names.Count > 1 ? $"{Detail}\nEach node uses the ones it has: {string.Join(", ", Names)}" : Detail;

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

    /// <summary>Gets what it is.</summary>
    private string Kind
    {
        get
        {
            if (!_isServer)
            {
                return "Skill";
            }

            return _isSkill ? "Skill and MCP server" : "MCP server";
        }
    }

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The description.</returns>
    public override string ToString() => $"{Name}, {Detail}";

    /// <summary>Stops asking for it.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Drop() => IsPicked = false;

    /// <summary>Adds what a node has.</summary>
    /// <param name="name">The node's name for it.</param>
    /// <param name="shortName">The name without that of a plugin.</param>
    /// <param name="isServer">Whether it is an MCP server.</param>
    /// <param name="node">The node.</param>
    internal void Add(string name, string shortName, bool isServer, string node)
    {
        var isFirstOfKind = Name.Length == 0 || (_isServer && !_isSkill && !isServer);
        var isShorter = shortName.Length < Name.Length && isServer != _isSkill;
        Name = isFirstOfKind || isShorter ? shortName : Name;
        _isServer |= isServer;
        _isSkill |= !isServer;
        if (!Names.Exists(known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase)))
        {
            Names.Add(name);
        }

        if (!Nodes.Contains(node))
        {
            Nodes.Add(node);
        }
    }

    /// <summary>Checks whether words appear in one of its names.</summary>
    /// <param name="words">The words.</param>
    /// <returns>Whether they do.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool Matches(string words) => Names.Exists(name => name.Contains(words, StringComparison.OrdinalIgnoreCase));
}
