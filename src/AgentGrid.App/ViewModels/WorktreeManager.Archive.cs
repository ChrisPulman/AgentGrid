// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Separates reversible archiving from physical checkout removal.</summary>
internal sealed partial class WorktreeManager
{
    /// <summary>Offers teardown only on a clean, idle checkout.</summary>
    internal void Archive()
    {
        if (Selected is not { Archived: false } entry)
        {
            return;
        }

        var text = $"{entry.Branch}\n{entry.Target}\nKeep the branch and files. Skip teardown if dirty.\n{ScriptPreview(entry.Options.Teardown)}";
        Confirm.Ask("Archive worktree?", text, "Archive", () => _ = RunAsync(async token =>
        {
            _main.RequireIdleWorktree(entry);
            var changes = await TaskWorktrees.InspectAsync(Root, entry.Target, entry.Branch, token);
            var command = entry.Options.Teardown;
            if (changes.Length == 0 && command.Length > 0)
            {
                await ExecuteAsync(entry, command, true, token);
            }

            var output = Details;
            await _main.DetachWorktreeAsync(entry);
            Save(entry with { Archived = true });
            Details = changes.Length == 0 ? output : changes;
            Status = changes.Length == 0 ? "Archived. Branch and checkout retained." : "Archived with local changes. Teardown skipped.";
        }));
    }

    /// <summary>Only removes archived, idle, clean worktrees through Git.</summary>
    internal void Remove()
    {
        if (Selected is not { Archived: true, Removed: false } entry)
        {
            return;
        }

        var text = $"Remove the clean checkout at {entry.Target}? Keep branch {entry.Branch} for later restoration.";
        Confirm.Ask("Remove checkout?", text, "Remove", () => _ = RunAsync(async token =>
        {
            RequireWrite();
            await _main.DetachWorktreeAsync(entry);
            RequireWrite();
            await TaskWorktrees.RemoveAsync(Root, entry.Target, entry.Branch, token);
            Save(entry with { Removed = true });
            Status = "Checkout removed. Open to restore from the saved branch.";
        }));
    }
}
