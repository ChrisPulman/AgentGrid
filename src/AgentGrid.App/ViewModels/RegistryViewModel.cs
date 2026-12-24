// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Searches the public registry of agents. It is only loaded when the owner asks for it.</summary>
/// <param name="owner">The list the agents are added to.</param>
/// <param name="load">Loads the registry.</param>
internal sealed class RegistryViewModel(LocalAgentsViewModel owner, Func<CancellationToken, Task<List<RegistryAgent>>> load) : ViewModel
{
    /// <summary>All agents of the registry.</summary>
    private List<RegistryAgent> _agents = [];

    /// <summary>Gets the agents that fit the search.</summary>
    public ObservableCollection<RegistryAgentViewModel> Items { get; } = [];

    /// <summary>Gets a value indicating whether the registry is shown.</summary>
    public bool IsOpen
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Gets or sets the search.</summary>
    public string? Search
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Show();
            }
        }
    }

    /// <summary>Gets what happens, or why the registry cannot be shown.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Loads the registry and shows it.</summary>
    /// <returns>A task that completes when the registry is shown.</returns>
    internal async Task OpenAsync()
    {
        Message = "Loading the registry…";
        try
        {
            _agents = await load(CancellationToken.None);
            Message = string.Empty;
            IsOpen = true;
            Show();
        }
        catch (IOException exception)
        {
            Message = exception.Message;
        }
    }

    /// <summary>Lists the agents that fit the search.</summary>
    private void Show()
    {
        Items.Clear();
        foreach (var agent in _agents)
        {
            if (agent.Fits(Search?.Trim() ?? string.Empty))
            {
                Items.Add(new(agent, owner));
            }
        }
    }
}
