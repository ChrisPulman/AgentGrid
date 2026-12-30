// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns the live and persisted groups for one project.</summary>
internal sealed partial class WorkspaceBoard : ViewModel
{
    /// <summary>The Master displaying this project.</summary>
    private readonly MainViewModel _main;

    /// <summary>The original project, even while another workspace is visible.</summary>
    private readonly ProjectViewModel _project;

    /// <summary>The private layout store.</summary>
    private readonly WorkspaceLayoutStore _store;

    /// <summary>The local copy used for quick open.</summary>
    private readonly string? _root;

    /// <summary>The local host that authorizes saves.</summary>
    private readonly HostViewModel? _local;

    /// <summary>Session labels stay unique across both groups, even after closing or moving tabs.</summary>
    private int _terminalNumber;

    /// <summary>Defers persistence while restoring or transferring a page.</summary>
    private bool _editing = true;

    /// <summary>Initializes a new instance of the <see cref="WorkspaceBoard"/> class.</summary>
    /// <param name="main">The Master.</param>
    /// <param name="project">The selected project.</param>
    /// <param name="store">The private layout store.</param>
    /// <param name="local">The local host identifier.</param>
    internal WorkspaceBoard(MainViewModel main, ProjectViewModel project, WorkspaceLayoutStore store, Guid local)
    {
        _main = main;
        _project = project;
        _store = store;
        _local = main.FindHost(local);
        _root = project.Info.FindFolder(local) is { Length: > 0 } path ? path : null;
        Left = new(Save);
        Right = new(Save);
        var layout = store.Load(Key);
        Height = layout.Height;
        Ratio = layout.Ratio;
        Open = layout.Open;
        Active = layout.ActiveGroup == 0 ? Left : Right;
        Restore(Left, layout.Left, layout.LeftIndex);
        Restore(Right, layout.Right, layout.RightIndex);
        _editing = false;
    }

    /// <summary>Gets the first group.</summary>
    public WorkspaceGroup Left { get; }

    /// <summary>Gets the second group.</summary>
    public WorkspaceGroup Right { get; }

    /// <summary>Gets the keyboard destination.</summary>
    public WorkspaceGroup Active { get; private set => Set(ref field, value); }

    /// <summary>Gets the current warning.</summary>
    public string Warning { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether the work area is expanded.</summary>
    public bool Open { get; private set => Set(ref field, value); }

    /// <summary>Gets the preferred pane height.</summary>
    public double Height { get; private set; }

    /// <summary>Gets the left group's share of the width.</summary>
    public double Ratio { get; private set; }

    /// <summary>Gets a value indicating whether this project has unsaved changes.</summary>
    internal bool Dirty => IsDirty(Left) || IsDirty(Right);

    /// <summary>Gets the stable project key.</summary>
    private string Key => _project.Info.Id.ToString("N");

    /// <summary>Gets the other group.</summary>
    private WorkspaceGroup Other => Active == Left ? Right : Left;

    /// <summary>Changes the preferred pane dimensions after a drag.</summary>
    /// <param name="height">The new height.</param>
    /// <param name="ratio">The new split.</param>
    internal void Resize(double height, double ratio)
    {
        const int minHeight = 120;
        const int maxHeight = 1200;
        const double minRatio = 0.1;
        const double maxRatio = 0.9;
        Height = Math.Clamp(height, minHeight, maxHeight);
        Ratio = Math.Clamp(ratio, minRatio, maxRatio);
        Save();
    }

    /// <summary>Expands or collapses without destroying resources.</summary>
    internal void Toggle()
    {
        Exploring = false;
        Open = !Open;
        Save();
    }

    /// <summary>Moves the keyboard destination.</summary>
    /// <param name="group">The new destination.</param>
    internal void Activate(WorkspaceGroup group)
    {
        if (group == Active && Open)
        {
            return;
        }

        Active = group;
        Open = true;
        Save();
    }

    /// <summary>Opens one new page in the current group.</summary>
    /// <param name="tab">The resource.</param>
    /// <returns>The initial load.</returns>
    internal async Task AddAsync(WorkspaceTab tab)
    {
        Exploring = false;
        Activate(Active);
        if (!Active.HasRoom)
        {
            Warning = "This group is full. Close a tab or use the other group.";
            return;
        }

        var page = Create(tab);
        Active.Pages.Add(page);
        Active.Selected = page;
        await page.Resource.LoadAsync();
    }

    /// <summary>Protects a page from accidental closing.</summary>
    internal void Pin()
    {
        if (Active.Selected is not { } page)
        {
            return;
        }

        page.Pinned = !page.Pinned;
        Save();
    }

    /// <summary>Transfers a live page without recreating the resource.</summary>
    internal void Move()
    {
        if (Active.Selected is not { } page || !Other.HasRoom)
        {
            return;
        }

        _editing = true;
        Active.Remove(page);
        Active = Other;
        Active.Pages.Add(page);
        Active.Selected = page;
        _editing = false;
        Save();
    }

    /// <summary>Closes only clean, unpinned resources.</summary>
    /// <returns>Completion of resource cleanup.</returns>
    internal async Task ClosePageAsync()
    {
        if (Active.Selected is not { } page)
        {
            return;
        }

        if (page.Pinned || page.Resource.Dirty)
        {
            Warning = page.Pinned ? "Unpin the tab before closing it." : "Save or revert your edits before closing this tab.";
            return;
        }

        Active.Remove(page);
        Save();
        await page.Resource.CloseAsync();
    }

    /// <summary>Stops live resources without removing durable references.</summary>
    /// <returns>The cleanup task.</returns>
    internal async Task ShutdownAsync()
    {
        StopSearch();
        Explorer.Cancel();
        foreach (var group in new[] { Left, Right })
        {
            foreach (var page in group.Pages)
            {
                await page.Resource.CloseAsync();
            }
        }
    }

    /// <summary>Checks for edits that have not been saved.</summary>
    /// <param name="group">The group.</param>
    /// <returns>Whether a file has unsaved changes.</returns>
    private static bool IsDirty(WorkspaceGroup group)
    {
        foreach (var page in group.Pages)
        {
            if (page.Resource.Dirty)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Creates a page without running a shell or opening a browser.</summary>
    /// <param name="tab">The durable reference.</param>
    /// <returns>The new page.</returns>
    private WorkspacePage Create(WorkspaceTab tab)
    {
        var page = new WorkspacePage(tab, new(tab, _project, _root, _local, text => _main.Composer.Prompt += $"\n\n{text}"));
        if (page.Resource.IsTerminal)
        {
            _terminalNumber++;
            page.IdentifyTerminal(_terminalNumber);
        }

        return page;
    }

    /// <summary>Restores selected tabs and reloads local documents.</summary>
    /// <param name="group">The destination.</param>
    /// <param name="tabs">The validated references.</param>
    /// <param name="index">The selected index.</param>
    private void Restore(WorkspaceGroup group, WorkspaceTab[] tabs, int index)
    {
        foreach (var tab in tabs)
        {
            var page = Create(tab);
            group.Pages.Add(page);
            _ = page.Resource.LoadAsync();
        }

        if (group.Pages.Count > 0)
        {
            group.Selected = group.Pages[index];
        }
    }

    /// <summary>Persists references and dimensions without saving terminal output or file contents.</summary>
    private void Save()
    {
        if (_editing)
        {
            return;
        }

        try
        {
            _store.Save(Key, new()
            {
                Open = Open,
                Height = Height,
                Ratio = Ratio,
                ActiveGroup = Active == Left ? 0 : 1,
                Left = Left.Snapshot(),
                Right = Right.Snapshot(),
                LeftIndex = Left.Index,
                RightIndex = Right.Index,
            });
            Warning = string.Empty;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Warning = "The workspace layout could not be saved. Check the Master profile and tab references.";
        }
    }
}
