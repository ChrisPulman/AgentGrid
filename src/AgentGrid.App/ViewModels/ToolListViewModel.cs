// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Lists the skills and MCP servers of a node.</summary>
internal sealed class ToolListViewModel : ViewModel
{
    /// <summary>All of them, the MCP servers first.</summary>
    private ToolEntry[] _all = [];

    /// <summary>Gets the ones that match the search.</summary>
    public ToolEntry[] Items { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets how many there are.</summary>
    public string Summary { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether there are any.</summary>
    public bool HasItems { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets the words to look for.</summary>
    public string? Search
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Filter();
            }
        }
    }

    /// <summary>Applies what a host reports about an agent.</summary>
    /// <param name="agent">The agent.</param>
    internal void Update(AgentInstallation agent)
    {
        var servers = Array.ConvertAll(agent.Servers, static name => new ToolEntry(name, IsServer: true, string.Empty));
        var skills = Array.ConvertAll(agent.Skills, static skill => new ToolEntry(skill.Name, IsServer: false, skill.Description));
        Array.Sort(servers, Compare);
        Array.Sort(skills, Compare);
        ToolEntry[] all = [.. servers, .. skills];

        // Hosts repeat their agents often, and an unchanged list must keep its place on the screen.
        if (_all.AsSpan().SequenceEqual(all))
        {
            return;
        }

        _all = all;
        HasItems = all.Length > 0;
        Summary = $"{Count(servers.Length, "MCP server")}, {Count(skills.Length, "skill")}";
        Filter();
    }

    /// <summary>Compares two names.</summary>
    /// <param name="left">The first one.</param>
    /// <param name="right">The second one.</param>
    /// <returns>Their order.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Compare(ToolEntry left, ToolEntry right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Counts in words.</summary>
    /// <param name="count">The number.</param>
    /// <param name="name">What is counted.</param>
    /// <returns>The words.</returns>
    private static string Count(int count, string name) => count == 1 ? $"1 {name}" : $"{count} {name}s";

    /// <summary>Shows the ones that match the search.</summary>
    private void Filter()
    {
        var words = Search?.Trim() ?? string.Empty;
        Items = words.Length == 0 ? _all : Array.FindAll(_all, entry => entry.Matches(words));
    }
}
