// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Manages durable local project checkouts independently of transient worker copies.</summary>
internal sealed partial class WorktreeManager : ViewModel
{
    /// <summary>The Master responsible for task routing.</summary>
    private readonly MainViewModel _main;

    /// <summary>The local node whose confirmed limits gate mutations.</summary>
    private readonly HostViewModel _host;

    /// <summary>The private Master registry.</summary>
    private readonly WorktreeStore _store;

    /// <summary>Cancellation for one active operation.</summary>
    private CancellationTokenSource? _cancel;

    /// <summary>Initializes a new instance of the <see cref="WorktreeManager"/> class.</summary>
    /// <param name="main">The active Master.</param>
    /// <param name="host">The local computer.</param>
    /// <param name="store">The Master registry.</param>
    /// <param name="root">The source checkout.</param>
    /// <param name="current">The selected linked checkout, if any.</param>
    internal WorktreeManager(MainViewModel main, HostViewModel host, WorktreeStore store, string root, WorktreeEntry? current)
    {
        _main = main;
        _host = host;
        _store = store;
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        LoadOptions();
        Reload(current?.Id);
    }

    /// <summary>Raised once a worktree has become the active project.</summary>
    internal event EventHandler<EventArgs>? Opened;

    /// <summary>Gets the exact local source folder.</summary>
    public string Root { get; }

    /// <summary>Gets the review dialog for this window.</summary>
    public ConfirmViewModel Confirm { get; } = new();

    /// <summary>Gets the status line.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Choose a checkout or create a new one.";

    /// <summary>Gets the inspection or script output.</summary>
    public string Details { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether an operation is active.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets whether the node permits local writes.</summary>
    public bool CanWrite => _host.IsOnline && _host.AllowsLocalEdits;

    /// <summary>Gets whether the owner permits full script execution.</summary>
    public bool CanExecute => _host.AllowsWorktreeScripts;

    /// <summary>Gets the current registry.</summary>
    public WorktreeEntry[] Entries { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the selected worktree.</summary>
    public WorktreeEntry? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Details = value?.Target ?? string.Empty;
            SelectScripts(value?.Options.Scripts ?? string.Empty);
            Raise(nameof(HasSelection));
            Raise(nameof(Archived));
            Raise(nameof(Removed));
        }
    }

    /// <summary>Gets whether a checkout is selected.</summary>
    public bool HasSelection => Selected is not null;

    /// <summary>Gets whether the worktree is archived.</summary>
    public bool Archived => Selected?.Archived == true;

    /// <summary>Gets whether the linked directory was cleaned up.</summary>
    public bool Removed => Selected?.Removed == true;

    /// <summary>Gets or sets the new or imported checkout path.</summary>
    public string Target { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the new branch name.</summary>
    public string Branch { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Tracks confirmed permissions while the window is visible.</summary>
    internal void WatchHost() => _host.PropertyChanged += OnPermissionChanged;

    /// <summary>Removes the window's host subscription.</summary>
    internal void StopWatchingHost() => _host.PropertyChanged -= OnPermissionChanged;

    /// <summary>Inspects a selected checkout without running scripts or changing its state.</summary>
    /// <returns>The inspection.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InspectAsync() => Selected is { } entry ? RunAsync(async token =>
    {
        var changes = await TaskWorktrees.InspectAsync(Root, entry.Target, entry.Branch, token);
        Details = changes.Length == 0 ? entry.Target : changes;
        Status = changes.Length == 0 ? "Clean working tree." : "Local files or changes prevent cleanup.";
    }) : Task.CompletedTask;

    /// <summary>Stops the current operation and keeps completed work available for review.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Cancel() => _cancel?.Cancel();

    /// <summary>Updates availability after the owner changes local limits or reconnects.</summary>
    /// <param name="sender">The local host.</param>
    /// <param name="args">The changed property.</param>
    private void OnPermissionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(HostViewModel.AllowsWorktreeScripts))
        {
            return;
        }

        Raise(nameof(CanWrite));
        Raise(nameof(CanExecute));
    }

    /// <summary>Reloads and selects a durable record.</summary>
    /// <param name="id">Preferred checkout.</param>
    private void Reload(Guid? id)
    {
        Entries = _store.Entries(Root);
        Selected = Array.Find(Entries, entry => entry.Id == id) ?? Array.Find(Entries, static entry => !entry.Archived) ?? Array.Find(Entries, static _ => true);
    }

    /// <summary>Records the worktree even when setup or provisioning subsequently fails.</summary>
    /// <param name="entry">The latest checkout state.</param>
    private void Save(WorktreeEntry entry)
    {
        _store.Save(entry);
        Reload(entry.Id);
    }

    /// <summary>Runs a single reviewed operation and reports partial progress.</summary>
    /// <param name="action">The operation.</param>
    /// <returns>The completed action.</returns>
    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (Busy)
        {
            return;
        }

        Busy = true;
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        Status = "Working…";
        try
        {
            await action(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            Status = "Stopped. Inspect the checkout before continuing.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Details = error.Message;
            Status = error.Message;
        }
        finally
        {
            _cancel = null;
            Busy = false;
        }
    }

    /// <summary>Enforces the node owner's current write and execution limits.</summary>
    /// <param name="script">The reviewed script, if any.</param>
    /// <exception cref="IOException">The host is disconnected or the necessary permission is absent.</exception>
    private void RequireWrite(string script = "")
    {
        if (!CanWrite)
        {
            throw new IOException("Connect a writable local node to change a worktree.");
        }

        if (script.Length > 0 && !CanExecute)
        {
            throw new IOException("The local node must grant Full permission before running a script.");
        }
    }
}
