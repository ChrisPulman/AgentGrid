// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>A movable page with one live resource, independent of its current group.</summary>
/// <param name="tab">The durable reference.</param>
/// <param name="resource">The resource owned by this page.</param>
internal sealed class WorkspacePage(WorkspaceTab tab, WorkspaceResource resource) : ViewModel
{
    /// <summary>Gets the live resource.</summary>
    public WorkspaceResource Resource { get; } = resource;

    /// <summary>Gets the stable reference with the current pin state.</summary>
    public WorkspaceTab Reference => Resource.Tab with { Pinned = Pinned };

    /// <summary>Gets or sets a value indicating whether closing requires unpinning.</summary>
    public bool Pinned
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Title));
            }
        }
    } = tab.Pinned;

    /// <summary>Gets the title for the tab selector.</summary>
    public string Title => Pinned ? $"★  {Label}" : Label;

    /// <summary>Gets the resource label.</summary>
    public string Label => Resource.Tab.Kind switch
    {
        "terminal" => "Terminal",
        "diff" => "Changes",
        _ => Resource.Tab.Target,
    };

    /// <inheritdoc/>
    public override string ToString() => Title;

    /// <summary>Tracks a successfully moved resource.</summary>
    /// <param name="path">The updated relative path.</param>
    internal void Relocate(string path)
    {
        Resource.Relocate(path);
        Raise(nameof(Label));
        Raise(nameof(Title));
    }
}
