// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;

namespace AgentGrid.App.ViewModels;

/// <summary>Retains each project's live resources while switching workspaces.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Boards opened in this Master session.</summary>
    private readonly Dictionary<Guid, WorkspaceBoard> _boards = [];

    /// <summary>Tracks resource shutdown for projects removed before the Master exits.</summary>
    private Task _removedWorkspaces = Task.CompletedTask;

    /// <summary>Gets the workspace for the selected project.</summary>
    public WorkspaceBoard Board
    {
        get
        {
            var project = Projects.Selected;
            var id = project.Info.Id;
            var board = _boards.GetValueOrDefault(id);
            if (board is null)
            {
                board = new(this, project, new(_store.Folder), FindLocalId());
                _boards[id] = board;
            }

            return board;
        }
    }

    /// <summary>Checks the project being removed, including hidden editors.</summary>
    /// <param name="id">The project identity.</param>
    /// <returns>Whether there are unsaved changes.</returns>
    internal bool HasWorkspaceEdits(Guid id) => _boards.TryGetValue(id, out var board) && board.Dirty;

    /// <summary>Retires a removed project before another project can claim its identity.</summary>
    /// <param name="id">The project identity.</param>
    internal void ReleaseWorkspace(Guid id)
    {
        if (_boards.Remove(id, out var board))
        {
            _removedWorkspaces = Task.WhenAll(_removedWorkspaces, board.ShutdownAsync());
        }
    }

    /// <summary>Checks editors before an explicit quit.</summary>
    /// <param name="quit">Closes the application.</param>
    internal void QuitWorkspace(Action quit)
    {
        foreach (var board in _boards.Values)
        {
            if (!board.Dirty)
            {
                continue;
            }

            Confirm.Ask("Discard unsaved edits?", "An editor has changes. Cancel to return and save them before quitting.", "Discard and quit", quit);
            return;
        }

        quit();
    }

    /// <summary>Closes resources before the host connections are released.</summary>
    /// <returns>Pending close operations.</returns>
    private async Task CloseBoardsAsync()
    {
        Projects.PropertyChanged -= OnWorkspaceChanged;
        await _removedWorkspaces;
        foreach (var board in _boards.Values)
        {
            await board.ShutdownAsync();
        }
    }

    /// <summary>Restores the newly selected project's work area.</summary>
    /// <param name="sender">The project list.</param>
    /// <param name="args">The selection change.</param>
    private void OnWorkspaceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(Projects.Selected))
        {
            return;
        }

        ApplyEnvironmentTheme();
        Raise(nameof(AccountOwner));
        Raise(nameof(Board));
        _services?.Refresh();
    }
}
