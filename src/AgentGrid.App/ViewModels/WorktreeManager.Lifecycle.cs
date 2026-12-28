// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Creates and restores registered checkouts after explicit review.</summary>
internal sealed partial class WorktreeManager
{
    /// <summary>Reviews the new branch, paths and any automatic setup.</summary>
    internal void Create()
    {
        var options = Snapshot();
        var target = Target.Trim();
        var branch = Branch.Trim();
        var name = branch.Length == 0 ? "generated task branch" : branch;
        var refresh = options.RefreshBase ? "Fetch origin first." : "Use local refs.";
        var text = $"{Root}\n→ {target}\n{name} from {options.BaseRef}. {refresh}\n{ProvisionPreview(options)}";
        Confirm.Ask("Create worktree?", text, "Create", () => _ = RunAsync(async token =>
        {
            RequireWrite(options.Setup);
            var path = CheckTarget(target, options);
            if (branch.Length > 0)
            {
                _ = WorktreeValidation.Entry(new(Guid.NewGuid(), Root, path, branch, options, false, false));
            }

            var actual = await TaskWorktrees.CreateAsync(Root, path, branch, options.BaseRef, options.RefreshBase, token);
            await ProvisionAsync(new(Guid.NewGuid(), Root, path, actual, options, false, false), token);
        }));
    }

    /// <summary>Registers an existing linked checkout without applying setup.</summary>
    internal void Import()
    {
        var options = Snapshot();
        var target = Target.Trim();
        _ = RunAsync(async token =>
        {
            var path = CheckTarget(target, options);
            var branch = await TaskWorktrees.ImportAsync(Root, path, token);
            Save(new(Guid.NewGuid(), Root, path, branch, options, false, false));
            Status = "Imported. No files changed or scripts ran.";
        });
    }

    /// <summary>Opens an existing checkout or offers to restore its retained branch.</summary>
    internal void Open()
    {
        if (Selected is not { } entry)
        {
            return;
        }

        if (entry.Removed)
        {
            var text = $"{entry.Branch}\n{entry.Target}\n{ProvisionPreview(entry.Options)}";
            Confirm.Ask("Restore worktree?", text, "Restore", () => _ = RunAsync(token => OpenAsync(entry, token)));
            return;
        }

        _ = RunAsync(token => OpenAsync(entry, token));
    }

    /// <summary>Lists provisioning side effects in execution order.</summary>
    /// <param name="options">The captured template.</param>
    /// <returns>The review text.</returns>
    private static string ProvisionPreview(WorktreeOptions options) =>
        $"Copy\n{options.Copies}\nShared links (edits affect originals)\n{options.Shares}\n{ScriptPreview(options.Setup)}";

    /// <summary>Validates the template and ensures the checkout is new to this registry.</summary>
    /// <param name="target">The requested checkout location.</param>
    /// <param name="options">The captured template.</param>
    /// <returns>The normalized path.</returns>
    /// <exception cref="IOException">The checkout is registered.</exception>
    private string CheckTarget(string target, WorktreeOptions options)
    {
        WorktreeValidation.Options(options);
        ValidateScripts(options.Scripts);
        var path = WorktreeValidation.PathKey(target);
        return _store.Find(path) is null ? path : throw new IOException("Already registered. Select the checkout and choose Open.");
    }

    /// <summary>Records the checkout before any optional changes so failures remain inspectable.</summary>
    /// <param name="entry">The registered checkout.</param>
    /// <param name="token">Operation cancellation.</param>
    /// <returns>The worktree operation.</returns>
    private async Task ProvisionAsync(WorktreeEntry entry, CancellationToken token)
    {
        Save(entry);
        var options = entry.Options;
        RequireWrite(options.Setup);
        await WorktreePaths.ApplyAsync(Root, entry.Target, options.Copies, options.Shares, token);
        if (options.Setup.Length > 0)
        {
            await ExecuteAsync(entry, options.Setup, false, token);
        }

        Status = "Worktree ready. Open it to start a task.";
    }

    /// <summary>Revalidates identity before switching the active project.</summary>
    /// <param name="entry">The registered checkout.</param>
    /// <param name="token">Operation cancellation.</param>
    /// <returns>The worktree operation.</returns>
    private async Task OpenAsync(WorktreeEntry entry, CancellationToken token)
    {
        var active = entry with { Archived = false, Removed = false };
        if (entry.Removed)
        {
            RequireWrite(entry.Options.Setup);
            await TaskWorktrees.ReopenAsync(Root, entry.Target, entry.Branch, token);
            await ProvisionAsync(active, token);
        }

        _ = await TaskWorktrees.InspectAsync(Root, entry.Target, entry.Branch, token);
        if (entry.Archived && !entry.Removed)
        {
            Save(active);
        }

        _main.OpenWorktree(active);
        Status = "Worktree opened.";
        Opened?.Invoke(this, EventArgs.Empty);
    }
}
