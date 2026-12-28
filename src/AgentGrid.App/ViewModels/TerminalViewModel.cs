// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using AgentGrid.Core.Client;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns terminal panes pinned to one explicitly selected project folder and host.</summary>
/// <param name="link">The selected host connection.</param>
/// <param name="folder">The exact project folder on that host.</param>
/// <param name="draft">Adds reviewed output to the prompt draft.</param>
internal sealed class TerminalViewModel(NodeLink link, string folder, Action<string> draft) : ViewModel
{
    /// <summary>Gets the exact folder used by every pane.</summary>
    public string Folder { get; } = folder;

    /// <summary>Gets the independent shell panes.</summary>
    public ObservableCollection<TerminalPaneViewModel> Panes { get; } = [];

    /// <summary>Gets a value indicating whether another pane can be opened.</summary>
    public bool CanSplit => Panes.Count < 2;

    /// <summary>Adds an unstarted pane; no process starts until the user chooses Start.</summary>
    internal void AddPane()
    {
        if (!CanSplit)
        {
            return;
        }

        Panes.Add(new(link, Folder, draft));
        Raise(nameof(CanSplit));
    }

    /// <summary>Reads output without issuing shell input.</summary>
    /// <returns>The pending reads.</returns>
    internal async Task ReadAsync()
    {
        foreach (var pane in Panes)
        {
            await pane.ReadAsync();
        }
    }

    /// <summary>Closes every session when its window closes.</summary>
    /// <returns>The pending close requests.</returns>
    internal async Task CloseAsync()
    {
        foreach (var pane in Panes)
        {
            await pane.CloseAsync();
        }
    }
}
