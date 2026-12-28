// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews individual index changes and commits only a selected staged file.</summary>
internal sealed partial class GitReviewManager
{
    /// <summary>Gets current changed files.</summary>
    public string[] Files { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the exact path selected for staging.</summary>
    public string? File
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            ClearHunks();
        }
    }

    /// <summary>Gets or sets whether to inspect staged changes instead of working changes.</summary>
    public bool Staged
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            ClearHunks();
            Raise(nameof(HunkAction));
        }
    }

    /// <summary>Gets the action appropriate to the hunk selection.</summary>
    public string HunkAction => Staged ? "Unstage selected hunk…" : "Stage selected hunk…";

    /// <summary>Gets the reviewed hunks in this checkout.</summary>
    public ReviewHunk[] Hunks { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the exact hunk to apply.</summary>
    public ReviewHunk? Hunk
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            HunkLines = DiffLine.Split(value?.Patch ?? string.Empty);
            Raise(nameof(HasHunk));
        }
    }

    /// <summary>Gets whether a hunk is selected.</summary>
    public bool HasHunk => Hunk is not null;

    /// <summary>Gets the lines of the selected patch.</summary>
    public DiffLine[] HunkLines { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the separate staged-file commit message.</summary>
    public string Message { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Reads the current selection from the index and worktree.</summary>
    /// <returns>The selected file's hunks.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LoadHunksAsync() => RunAsync(async token =>
    {
        ClearHunks();
        var path = File ?? throw new IOException("Select a changed file first.");
        Hunks = await ReviewHunks.ListAsync(Root, path, Staged, token);
        Hunk = Array.Find(Hunks, static _ => true);
        Status = Hunks.Length == 0 ? "No hunks in this view. Try switching the staged filter." : $"{path} · {Hunks.Length} hunks";
    });

    /// <summary>Asks to stage or unstage only the displayed patch.</summary>
    internal void ApplyHunk()
    {
        if (Hunk is not { } selected || selected.Path != File || selected.Staged != Staged)
        {
            Status = "Select a current hunk first.";
            return;
        }

        var action = selected.Staged ? "Unstage" : "Stage";
        var text = $"{Root}\n{selected.Path}\nOnly the index changes. Working files stay intact.\n\n{selected.Patch}";
        Confirm.Ask($"{action} one hunk?", text, action, () => _ = RunAsync(async token =>
        {
            RequireWrite();
            await ReviewHunks.ApplyAsync(Root, selected, token);
            await ReloadAfterWriteAsync(selected.Path, token);
            Status = selected.Staged ? "Hunk unstaged. Load hunks to review the remaining changes." : "Hunk staged. Review the staged file before committing.";
        }));
    }

    /// <summary>Previews the exact selected staged file and message.</summary>
    /// <returns>The preview operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PreviewCommitAsync() => RunAsync(async token =>
    {
        RequireWrite();
        var path = File ?? throw new IOException("Select the staged file to commit.");
        var message = Message.Trim();
        if (message.Length == 0)
        {
            throw new IOException("Enter a commit message first.");
        }

        var preview = await ReviewCommits.PreviewAsync(Root, path, token);
        var text = $"{Root}\n{preview.Branch} · {preview.Path}\nOnly staged changes in this file will be committed.\n\n{message}\n\n{preview.Patch}";
        Status = "Review the staged file and message.";
        Confirm.Ask("Commit this staged file?", text, "Commit staged file", () => _ = RunAsync(async confirmed =>
        {
            RequireWrite();
            var commit = await ReviewCommits.CommitAsync(Root, preview, message, confirmed);
            Message = string.Empty;
            await ReloadAfterWriteAsync(path, confirmed);
            Status = $"Committed {path} · {commit}";
        }));
    });

    /// <summary>Rebuilds the staging selection after a repository read.</summary>
    /// <param name="preferred">Previously selected file.</param>
    private void LoadFiles(string? preferred)
    {
        List<string> files = [];
        foreach (var change in _project.Changes)
        {
            files.Add(change.Path);
        }

        Files = [.. files];
        File = Array.Find(Files, path => path == preferred) ?? Array.Find(Files, static _ => true);
    }

    /// <summary>Discards the previously displayed patch.</summary>
    private void ClearHunks()
    {
        Hunks = [];
        Hunk = null;
    }

    /// <summary>Invalidates old review anchors until the original diff is reread.</summary>
    /// <param name="path">The changed file.</param>
    /// <param name="token">Stops the additional history read.</param>
    /// <returns>The updated review state.</returns>
    private async Task ReloadAfterWriteAsync(string path, CancellationToken token)
    {
        _project.Review.Invalidate();
        ClearLease();
        ClearHunks();
        ResetComparison();
        Graph = string.Empty;
        await _project.RefreshAsync();
        LoadFiles(path);
        await LoadOriginsAsync(token);
        Graph = await ReviewComparisons.GraphAsync(Root, token);
    }
}
