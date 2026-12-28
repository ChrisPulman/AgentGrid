// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>A resizable stack of workspace pages.</summary>
/// <param name="changed">Persists a selection change.</param>
internal sealed class WorkspaceGroup(Action changed) : ViewModel
{
    /// <summary>Gets the ordered pages.</summary>
    public ObservableCollection<WorkspacePage> Pages { get; } = [];

    /// <summary>Gets or sets the visible page.</summary>
    public WorkspacePage? Selected
    {
        get;
        set
        {
            var valid = value is null ? Pages.Count == 0 : Pages.Contains(value);
            if (valid && Set(ref field, value))
            {
                changed();
            }
        }
    }

    /// <summary>Gets the selected index for persistence.</summary>
    public int Index => Math.Max(0, Pages.IndexOf(Selected!));

    /// <summary>Gets a value indicating whether a page can be added.</summary>
    public bool HasRoom => Pages.Count < 32;

    /// <summary>Releases the selection before a transfer.</summary>
    /// <param name="page">The departing page.</param>
    internal void Remove(WorkspacePage page)
    {
        var index = Index;
        _ = Pages.Remove(page);
        if (Pages.Count == 0)
        {
            Selected = null;
        }
        else
        {
            Selected = Pages[Math.Min(index, Pages.Count - 1)];
        }
    }

    /// <summary>Captures references without shell contents or editor buffers.</summary>
    /// <returns>The durable page references.</returns>
    internal WorkspaceTab[] Snapshot()
    {
        var tabs = new WorkspaceTab[Pages.Count];
        for (var i = 0; i < tabs.Length; i++)
        {
            tabs[i] = Pages[i].Reference;
        }

        return tabs;
    }
}
