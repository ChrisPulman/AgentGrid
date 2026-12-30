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
    /// <summary>The outstanding removal, also awaited during window shutdown.</summary>
    private Task _removal = Task.CompletedTask;

    /// <summary>Gets the exact folder used by every pane.</summary>
    public string Folder { get; } = folder;

    /// <summary>Gets the independent shell panes.</summary>
    public ObservableCollection<TerminalPaneViewModel> Panes { get; } = [];

    /// <summary>Gets a value indicating whether another pane can be opened.</summary>
    public bool CanSplit => Panes.Count < 2;

    /// <summary>Gets the check for the original project draft.</summary>
    internal Func<bool>? DraftAvailable { get; init; }

    /// <summary>Adds an unstarted pane; no process starts until the user chooses Start.</summary>
    internal void AddPane()
    {
        if (!CanSplit)
        {
            return;
        }

        Panes.Add(new(link, Folder, draft) { DraftAvailable = DraftAvailable });
        foreach (var pane in Panes)
        {
            pane.CanRemove = !CanSplit;
        }

        Raise(nameof(CanSplit));
    }

    /// <summary>Stops one pane while leaving the other session intact.</summary>
    /// <param name="pane">The pane to remove.</param>
    /// <returns>The close operation.</returns>
    internal Task RemovePaneAsync(TerminalPaneViewModel pane)
    {
        if (CanSplit || !Panes.Contains(pane) || !_removal.IsCompleted)
        {
            return _removal;
        }

        foreach (var item in Panes)
        {
            item.CanRemove = false;
        }

        pane.Detached = true;
        _removal = RemoveAsync(pane);
        return _removal;
    }

    /// <summary>Reads output without issuing shell input.</summary>
    /// <returns>The pending reads.</returns>
    internal Task ReadAsync() => Panes.Count switch
    {
        0 => Task.CompletedTask,
        1 => Panes[0].ReadAsync(),
        _ => Task.WhenAll(Panes[0].ReadAsync(), Panes[1].ReadAsync()),
    };

    /// <summary>Closes every session when its window closes.</summary>
    /// <returns>The pending close requests.</returns>
    internal async Task CloseAsync()
    {
        await _removal;
        foreach (var pane in Panes)
        {
            await pane.CloseAsync();
        }
    }

    /// <summary>Finishes closing the removed pane.</summary>
    /// <param name="pane">The removed pane.</param>
    /// <returns>The close operation.</returns>
    private async Task RemoveAsync(TerminalPaneViewModel pane)
    {
        await pane.CloseAsync();
        _ = Panes.Remove(pane);
        Raise(nameof(CanSplit));
    }
}
