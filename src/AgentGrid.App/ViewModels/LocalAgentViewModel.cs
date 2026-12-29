// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows an agent that is installed on this computer.</summary>
/// <param name="agent">The agent.</param>
/// <param name="isAdded">Whether it was added by hand.</param>
/// <param name="isEnabled">Whether the grid may use it.</param>
/// <param name="owner">The list.</param>
internal sealed class LocalAgentViewModel(AgentSpec agent, bool isAdded, bool isEnabled, LocalAgentsViewModel owner) : ViewModel
{
    /// <summary>Gets its name.</summary>
    public string Name => agent.Name;

    /// <summary>Gets only the provider profile location, never the rest of its environment.</summary>
    public string ProfileFolder => agent.Environment.TryGetValue(AgentProducts.GetHomeVariable(agent.Kind), out var folder) ? folder : string.Empty;

    /// <summary>Gets its product and program.</summary>
    public string Detail => $"{agent.Kind}, {agent.Path}";

    /// <summary>Gets a value indicating whether it can be removed. One that was found can only be turned off.</summary>
    public bool CanRemove => isAdded;

    /// <summary>Gets or sets a value indicating whether the grid may use it.</summary>
    public bool IsEnabled
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                owner.Enable(agent.Name, value);
            }
        }
    } = isEnabled;

    /// <summary>Removes it from the grid. The program stays installed.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Remove() => owner.Remove(agent.Name);
}
