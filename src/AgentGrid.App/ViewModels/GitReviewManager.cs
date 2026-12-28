// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Scopes review operations to one selected local checkout and the node owner's current limits.</summary>
internal sealed partial class GitReviewManager : ViewModel
{
    /// <summary>The Master containing the selected location.</summary>
    private readonly MainViewModel _main;

    /// <summary>The project whose original review anchors must be preserved.</summary>
    private readonly ProjectViewModel _project;

    /// <summary>The reviewed checkout location.</summary>
    private readonly PlaceViewModel _place;

    /// <summary>The node confirming the owner's effective limits.</summary>
    private readonly HostViewModel _host;

    /// <summary>The current operation.</summary>
    private CancellationTokenSource? _cancel;

    /// <summary>Initializes a new instance of the <see cref="GitReviewManager"/> class.</summary>
    /// <param name="main">The Master.</param>
    /// <param name="project">The selected project.</param>
    /// <param name="place">The local checkout.</param>
    /// <param name="host">The owner of this checkout.</param>
    internal GitReviewManager(MainViewModel main, ProjectViewModel project, PlaceViewModel place, HostViewModel host)
    {
        _main = main;
        _project = project;
        _place = place;
        _host = host;
        LoadFiles(project.Change?.Path);
    }

    /// <summary>Gets the exact local folder.</summary>
    public string Root => _place.Path;

    /// <summary>Gets the current branch.</summary>
    public string Branch { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a short result or error.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the recent branch history.</summary>
    public string Graph { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether an operation is running.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets the explicit confirmation for this review.</summary>
    public ConfirmViewModel Confirm { get; } = new();

    /// <summary>Stops the active Git command.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Cancel() => _cancel?.Cancel();

    /// <summary>Reads live repository data without modifying the index.</summary>
    /// <returns>The refresh.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RefreshAsync() => RunAsync(async token =>
    {
        ClearLease();
        ResetComparison();
        ClearHunks();
        await _project.RefreshAsync();
        LoadFiles(File);
        await LoadOriginsAsync(token);
        Graph = await ReviewComparisons.GraphAsync(Root, token);
        Turns = await ReviewTurns.ListAsync(Root, _place.HostId, token);
        Turn = Array.Find(Turns, static item => item.Paths.Length > 0);
        Status = $"{Branch} · {Files.Length} changed files · {Turns.Length} retained turns";
    });

    /// <summary>Serializes operations, including the second validation after a review.</summary>
    /// <param name="action">The reviewed action.</param>
    /// <returns>The pending operation.</returns>
    /// <exception cref="IOException">The local checkout has no current branch.</exception>
    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (Busy || Confirm.IsOpen)
        {
            return;
        }

        Busy = true;
        using var source = new CancellationTokenSource();
        _cancel = source;
        Status = "Reading repository…";
        try
        {
            CheckLocation();
            Branch = await GroupBranches.ReadAsync(Root, source.Token);
            if (Branch.Length == 0)
            {
                throw new IOException("Select a Git checkout on a local branch.");
            }

            CheckLocation();
            await action(source.Token);
        }
        catch (OperationCanceledException)
        {
            Status = "Stopped. Refresh to check the repository state.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = error.Message;
        }
        finally
        {
            _cancel = null;
            Busy = false;
        }
    }

    /// <summary>Rejects changed project, host or checkout identity.</summary>
    /// <exception cref="IOException">The location is no longer active.</exception>
    private void CheckLocation()
    {
        if (!_host.IsOnline || _main.Projects.Selected != _project || _project.Place != _place || _project.Info.FindFolder(_place.HostId) != Root)
        {
            throw new IOException("The selected project or local connection changed. Reopen Git review.");
        }
    }

    /// <summary>Rechecks permissions and local writers immediately before changing Git state.</summary>
    /// <exception cref="IOException">This computer is read-only.</exception>
    private void RequireWrite()
    {
        CheckLocation();
        if (!_host.AllowsLocalEdits)
        {
            throw new IOException("The local node must allow edits to change Git state.");
        }

        _main.RequireIdleRoot(_project.Info.Id, Root, _place.HostId);
    }
}
