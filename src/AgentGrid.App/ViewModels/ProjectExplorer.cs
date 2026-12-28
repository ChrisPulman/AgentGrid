// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Coordinates explicit local project actions with a bounded expandable tree.</summary>
/// <param name="board">The owning set of tabs.</param>
/// <param name="root">The local project root, when available.</param>
internal sealed partial class ProjectExplorer(WorkspaceBoard board, string? root) : ViewModel
{
    /// <summary>The current operation, cancelled when the Master closes.</summary>
    private CancellationTokenSource? _operation;

    /// <summary>Gets the visible tree rows.</summary>
    public ObservableCollection<ExplorerEntry> Entries { get; } = [];

    /// <summary>Gets or sets the selected file or folder.</summary>
    public ExplorerEntry? Selected
    {
        get;
        set
        {
            if (Set(ref field, value) && value is not null)
            {
                Destination = value.Path;
            }
        }
    }

    /// <summary>Gets or sets the project-relative destination.</summary>
    public string Destination { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether an operation is active.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets the visible result.</summary>
    public string Message { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Stops a pending search or write before its commit point.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Cancel() => _operation?.Cancel();

    /// <summary>Loads the project root.</summary>
    /// <returns>The listing.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RefreshAsync() => RunAsync(ResetAsync);

    /// <summary>Expands the selection or opens its editor.</summary>
    /// <returns>The listing or file read.</returns>
    internal Task OpenAsync()
    {
        if (Selected is not { } entry)
        {
            Message = "Select a file or folder first.";
            return Task.CompletedTask;
        }

        return entry.Directory ? RunAsync((folder, token) => ExpandAsync(folder, entry, token)) : board.OpenFileAsync(entry.Path);
    }

    /// <summary>Creates a new empty file.</summary>
    /// <returns>The creation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NewFileAsync() => CreateAsync(false);

    /// <summary>Creates a new empty directory.</summary>
    /// <returns>The creation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task NewFolderAsync() => CreateAsync(true);

    /// <summary>Moves or renames the selected item.</summary>
    /// <returns>The move.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MoveAsync() => RunAsync(async (folder, token) =>
    {
        if (Selected is not { } source)
        {
            Message = "Select a file or folder to move.";
            return;
        }

        var target = Destination;
        await WorkspaceFiles.MoveAsync(folder, source.Path, target, () => board.Writable, token);
        board.Relocate(source.Path, target);
        await ResetAsync(folder, token);
        Message = $"Moved {source.Path} to {target}.";
    });

    /// <summary>Runs a local operation and preserves a readable failure state.</summary>
    /// <param name="action">The requested operation.</param>
    /// <returns>The pending work.</returns>
    private async Task RunAsync(Func<string, CancellationToken, Task> action)
    {
        if (Busy)
        {
            return;
        }

        if (root is null)
        {
            Message = "Choose a project with a folder on this computer.";
            return;
        }

        using var operation = new CancellationTokenSource();
        _operation = operation;
        Busy = true;
        Message = string.Empty;
        try
        {
            await action(root, operation.Token);
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            Message = "Stopped.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Message = error.Message;
        }
        finally
        {
            Busy = false;
            _operation = null;
        }
    }

    /// <summary>Creates an item at a new path without overwriting existing content.</summary>
    /// <param name="directory">Whether a directory is requested.</param>
    /// <returns>The creation and refresh.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task CreateAsync(bool directory) => RunAsync(async (folder, token) =>
    {
        var path = Destination;
        await WorkspaceFiles.CreateAsync(folder, path, directory, () => board.Writable, token);
        await ResetAsync(folder, token);
        Message = $"Created {path}.";
        if (!directory)
        {
            await board.OpenFileAsync(path);
        }
    });

    /// <summary>Loads the top level of the tree.</summary>
    /// <param name="folder">The local project root.</param>
    /// <param name="token">Stops enumeration.</param>
    /// <returns>The pending listing.</returns>
    private async Task ResetAsync(string folder, CancellationToken token)
    {
        var rows = await WorkspaceFiles.ListAsync(folder, string.Empty, token);
        ClearResults();
        Selected = null;
        Destination = string.Empty;
        Entries.Clear();
        Insert(rows, 0, 0);
        Message = board.Writable ? "Open a file or expand a folder." : "Read-only. Reconnect to a writable local node to make changes.";
    }

    /// <summary>Expands or collapses one visible subtree.</summary>
    /// <param name="folder">The project root.</param>
    /// <param name="entry">The selected folder.</param>
    /// <param name="token">Stops enumeration.</param>
    /// <returns>The pending listing.</returns>
    private async Task ExpandAsync(string folder, ExplorerEntry entry, CancellationToken token)
    {
        var index = Entries.IndexOf(entry);
        if (entry.Expanded)
        {
            while (index + 1 < Entries.Count && Entries[index + 1].Depth > entry.Depth)
            {
                Entries.RemoveAt(index + 1);
            }
        }
        else
        {
            var paths = await WorkspaceFiles.ListAsync(folder, entry.Path, token);
            Insert(paths, index + 1, entry.Depth + 1);
        }

        Entries[index] = entry with { Expanded = !entry.Expanded };
        Selected = Entries[index];
    }

    /// <summary>Inserts one level in display order.</summary>
    /// <param name="paths">The normalized paths.</param>
    /// <param name="index">The insertion point.</param>
    /// <param name="depth">The display depth.</param>
    private void Insert(string[] paths, int index, int depth)
    {
        foreach (var path in paths)
        {
            Entries.Insert(index, new(path.TrimEnd('/'), path.EndsWith('/'), depth));
            index++;
        }
    }
}
