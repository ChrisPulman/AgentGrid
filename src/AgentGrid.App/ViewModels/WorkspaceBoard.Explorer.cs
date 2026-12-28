// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.App.ViewModels;

/// <summary>Coordinates file operations with the live tabs of a local project.</summary>
internal sealed partial class WorkspaceBoard
{
    /// <summary>Gets the file explorer for this project.</summary>
    public ProjectExplorer Explorer { get => field ??= new(this, _root); }

    /// <summary>Gets the active tool visibility.</summary>
    public bool Exploring
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(GroupsVisible));
            }
        }
    }

    /// <summary>Gets a value indicating whether the tab groups are visible.</summary>
    public bool GroupsVisible => !Exploring && !Searching;

    /// <summary>Gets a value indicating whether local edits are currently permitted.</summary>
    internal bool Writable => _local is { IsOnline: true, AllowsLocalEdits: true };

    /// <summary>Gets the platform path comparison.</summary>
    private static StringComparison PathComparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Asks before an explicit multi-file edit.</summary>
    /// <param name="description">The scope and impact.</param>
    /// <param name="apply">Performs only the reviewed edit.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ConfirmChanges(string description, Action apply) => _main.Confirm.Ask("Replace project text?", description, "Replace and save", apply);

    /// <summary>Opens the project tree or returns to the current tabs.</summary>
    /// <returns>The initial folder load.</returns>
    internal async Task BrowseAsync()
    {
        StopSearch();
        Activate(Active);
        Exploring = !Exploring;
        if (!Exploring)
        {
            return;
        }

        await Explorer.RefreshAsync();
    }

    /// <summary>Opens or activates an existing project file.</summary>
    /// <param name="path">The relative path.</param>
    /// <returns>The resource load.</returns>
    internal async Task OpenFileAsync(string path)
    {
        Exploring = false;
        foreach (var group in new[] { Left, Right })
        {
            foreach (var page in group.Pages)
            {
                if (!page.Resource.IsFile || !SamePath(page.Label, path))
                {
                    continue;
                }

                Activate(group);
                group.Selected = page;
                return;
            }
        }

        await AddAsync(new("file", path));
    }

    /// <summary>Moves open tabs with the changed file or folder without losing unsaved edits.</summary>
    /// <param name="source">The source path.</param>
    /// <param name="target">The new path.</param>
    internal void Relocate(string source, string target)
    {
        foreach (var page in Affected(source))
        {
            page.Relocate($"{target}{page.Label[source.Length..]}");
        }

        Save();
    }

    /// <summary>Lists file tabs matching the path or one of its descendants.</summary>
    /// <param name="path">The selected path.</param>
    /// <returns>All affected tabs.</returns>
    internal IEnumerable<WorkspacePage> Affected(string path)
    {
        foreach (var group in new[] { Left, Right })
        {
            foreach (var page in group.Pages)
            {
                if (page.Resource.IsFile && (SamePath(page.Label, path) || page.Label.StartsWith($"{path}/", PathComparison)))
                {
                    yield return page;
                }
            }
        }
    }

    /// <summary>Compares project-relative paths using the platform convention.</summary>
    /// <param name="left">First path.</param>
    /// <param name="right">Second path.</param>
    /// <returns>Whether they name the same project file.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool SamePath(string left, string right) => string.Equals(left, right, PathComparison);
}
