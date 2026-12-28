// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Previews literal replacements and applies only reviewed, unchanged versions.</summary>
internal sealed partial class ProjectExplorer
{
    /// <summary>Gets or sets the literal search text.</summary>
    public string Query
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                ClearResults();
            }
        }
    } = string.Empty;

    /// <summary>Gets or sets the literal replacement.</summary>
    public string Replacement { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets a value indicating whether character case must match.</summary>
    public bool MatchCase
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                ClearResults();
            }
        }
    }

    /// <summary>Gets the last completed search.</summary>
    public ProjectHit[] Hits { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the selected result.</summary>
    public ProjectHit? Hit { get; set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the complete search can be applied.</summary>
    public bool CanReplaceAll { get; private set => Set(ref field, value); }

    /// <summary>Searches the entire supported project tree.</summary>
    /// <returns>The current scan.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FindAsync() => RunAsync(async (folder, token) =>
    {
        ClearResults();
        if (Query.Length == 0)
        {
            Message = "Enter the text to find.";
            return;
        }

        var comparison = MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var result = await ProjectSearch.FindAsync(folder, Query, comparison, token);
        token.ThrowIfCancellationRequested();
        Hits = result.Hits;
        CanReplaceAll = !result.Limited && result.Skipped == 0 && Hits.Length > 0;
        var note = result.Limited ? " Search limit reached. Replace individual files only." : string.Empty;
        Message = $"Matching files · {Hits.Length}    Skipped · {result.Skipped}{note}";
    });

    /// <summary>Opens the selected matching file.</summary>
    /// <returns>The editor load.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OpenHitAsync() => Hit is null ? Task.CompletedTask : board.OpenFileAsync(Hit.Path);

    /// <summary>Confirms changes in the selected file only.</summary>
    internal void ReplaceFile()
    {
        if (Hit is { } selected)
        {
            Confirm([selected]);
        }
    }

    /// <summary>Confirms changes across a complete search.</summary>
    internal void ReplaceAll()
    {
        if (CanReplaceAll)
        {
            Confirm(Hits);
        }
    }

    /// <summary>Invalidates a stale preview and releases the previous snapshots.</summary>
    private void ClearResults()
    {
        Hit = null;
        Hits = [];
        CanReplaceAll = false;
    }

    /// <summary>Captures the exact targets and replacement before asking for approval.</summary>
    /// <param name="hits">The reviewed files.</param>
    private void Confirm(ProjectHit[] hits)
    {
        if (!board.Writable)
        {
            Message = "The local project is read-only.";
            return;
        }

        var replacement = Replacement;
        var count = 0;
        foreach (var hit in hits)
        {
            count += hit.Count;
        }

        var description = $"Replace {count} {(count == 1 ? "occurrence" : "occurrences")} of “{Query}” with “{replacement}” in {hits.Length} {(hits.Length == 1 ? "file" : "files")}?"
            + " Each file is saved immediately. A conflict stops further writes.";
        board.ConfirmChanges(description, () => _ = RunAsync((folder, token) => ApplyAsync(folder, hits, replacement, token)));
    }

    /// <summary>Validates the whole selection first and rechecks each file when writing.</summary>
    /// <param name="folder">The local project.</param>
    /// <param name="hits">The exact reviewed hits.</param>
    /// <param name="replacement">The approved replacement.</param>
    /// <param name="token">Stops before committing another file.</param>
    /// <returns>The replacement operation.</returns>
    /// <exception cref="IOException">A changed version stops the review and is reported to the user.</exception>
    private async Task ApplyAsync(string folder, ProjectHit[] hits, string replacement, CancellationToken token)
    {
        var completed = 0;
        try
        {
            foreach (var hit in hits)
            {
                CheckEditors(hit);
                var current = await WorkspaceFiles.OpenAsync(folder, hit.Path, token);
                if (current.Encoding != hit.Original.Encoding || current.Text != hit.Original.Text || !WorkspaceFiles.CanWrite(folder, hit.Path))
                {
                    throw new IOException($"Review {hit.Path} again. Its content or permissions changed.");
                }

                _ = hit.Replace(replacement);
            }

            foreach (var hit in hits)
            {
                CheckEditors(hit);
                _ = await WorkspaceFiles.WriteAsync(folder, hit.Path, hit.Original, hit.Replace(replacement), (hit.Original.Encoding, "Preserve"), () => board.Writable, token);
                completed++;
                foreach (var page in board.Affected(hit.Path))
                {
                    await page.Resource.LoadAsync();
                }
            }

            Message = $"Saved {completed} {(completed == 1 ? "file" : "files")}. Search again to review the result.";
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Message = $"Stopped after saving {completed} of {hits.Length} files. {error.Message}";
        }
        finally
        {
            ClearResults();
        }
    }

    /// <summary>Requires a clean editor for every target.</summary>
    /// <param name="hit">The proposed target.</param>
    /// <exception cref="IOException">An open editor has unsaved text.</exception>
    private void CheckEditors(ProjectHit hit)
    {
        foreach (var page in board.Affected(hit.Path))
        {
            if (page.Resource.Dirty)
            {
                throw new IOException($"Save or revert the edits in {hit.Path} first.");
            }
        }
    }
}
