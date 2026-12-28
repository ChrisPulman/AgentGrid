// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Filters observed file changes without assigning unobserved work to a contributor.</summary>
internal sealed partial class GitReviewManager
{
    /// <summary>The complete snapshot for the selected checkout.</summary>
    private OriginRow[] _observations = [];

    /// <summary>Gets whether this checkout records file transitions.</summary>
    public bool CollectOrigins { get; private set => Set(ref field, value); }

    /// <summary>Gets the collection notice for the current checkout.</summary>
    public string OriginNotice { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the selectable origin labels.</summary>
    public string[] OriginKinds { get; } = ["All origins", "Worker", "Human", "Unknown", "Ambiguous"];

    /// <summary>Gets or sets the selected category.</summary>
    public int OriginKind
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                FilterOrigins();
            }
        }
    }

    /// <summary>Gets or sets the parent task search.</summary>
    public string OriginTask
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                FilterOrigins();
            }
        }
    } = string.Empty;

    /// <summary>Gets or sets the worker search.</summary>
    public string OriginWorker
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                FilterOrigins();
            }
        }
    } = string.Empty;

    /// <summary>Gets the visible evidence.</summary>
    public OriginRow[] Origins { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets the result count or empty state.</summary>
    public string OriginSummary { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Confirms the retention decision for the local checkout.</summary>
    internal void ToggleOrigins()
    {
        var enable = !CollectOrigins;
        var title = enable ? "Collect change attribution?" : "Stop and erase attribution?";
        var details = enable
            ? "Record future worker merges and editor saves on this computer. Retain file paths, object IDs, times, tasks and worker identities outside the repository."
            : "Delete this checkout's attribution history on this computer. This cannot be undone. Project files and Git history stay intact.";
        Confirm.Ask(title, $"{Root}\n\n{details}", enable ? "Enable collection" : "Stop and erase", () => _ = RunAsync(async token =>
        {
            await OriginStore.SetEnabledAsync(Root, enable, token);
            await ReadOriginsAsync(token);
            Status = enable ? "Recording future changes in this checkout." : "Collection stopped and local attribution erased.";
        }));
    }

    /// <summary>Rebuilds evidence for the current working files.</summary>
    /// <param name="token">Stops the inspection.</param>
    /// <returns>The pending refresh.</returns>
    private async Task LoadOriginsAsync(CancellationToken token)
    {
        _observations = [];
        FilterOrigins();
        try
        {
            await ReadOriginsAsync(token);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            CollectOrigins = true;
            OriginNotice = $"Attribution unavailable. {error.Message}";
        }
    }

    /// <summary>Retrieves evidence independently of Git actions.</summary>
    /// <param name="token">Stops attribution reads.</param>
    /// <returns>The current observations.</returns>
    private async Task ReadOriginsAsync(CancellationToken token)
    {
        CollectOrigins = await OriginStore.EnabledAsync(Root, token);
        OriginNotice = "Collection is on. Evidence describes changes to each file. It does not identify the author of every line.";
        if (CollectOrigins)
        {
            _observations = await OriginReview.ReadAsync(Root, Files, token);
        }

        FilterOrigins();
    }

    /// <summary>Applies category, task and worker criteria together.</summary>
    private void FilterOrigins()
    {
        List<OriginRow> visible = [];
        foreach (var row in _observations)
        {
            if (MatchesOrigin(row))
            {
                visible.Add(row);
            }
        }

        Origins = [.. visible];
        OriginSummary = _observations.Length == 0
            ? "No changes to review. Refresh after editing files."
            : $"Showing {visible.Count} of {_observations.Length} observations · Newest first per file";
    }

    /// <summary>Checks the evidence for a matching actor and task.</summary>
    /// <param name="row">One observed transition.</param>
    /// <returns>Whether all active filters match.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool MatchesOrigin(OriginRow row) =>
        (OriginKind <= 0 || row.Kind == OriginKinds[OriginKind])
        && row.Task.Contains(OriginTask.Trim(), StringComparison.OrdinalIgnoreCase)
        && (string.IsNullOrWhiteSpace(OriginWorker) || (row.Task.Length != 0 && row.Actor.Contains(OriginWorker.Trim(), StringComparison.OrdinalIgnoreCase)));
}
