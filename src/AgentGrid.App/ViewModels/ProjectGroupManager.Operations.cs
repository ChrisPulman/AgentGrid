// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Applies and verifies one local change at a time.</summary>
internal sealed partial class ProjectGroupManager
{
    /// <summary>Describes local retention for one root.</summary>
    /// <param name="checkpoint">The latest observation.</param>
    /// <returns>The status label.</returns>
    private static string DescribeCheckpoint(TurnCheckpoint? checkpoint) => checkpoint switch
    {
        null => "No checkpoint",
        { IsComplete: false } => "Capture in progress",
        _ => $"Sealed · {checkpoint.Paths.Length} changed · {checkpoint.Created.LocalDateTime:g}",
    };

    /// <summary>Revalidates group, project and permissions before the operation.</summary>
    /// <param name="group">The reviewed group.</param>
    /// <param name="root">The current member.</param>
    /// <param name="operation">The action or retry.</param>
    /// <param name="restoreId">The approved recovery identity.</param>
    /// <param name="token">Stops the sequence.</param>
    /// <returns>The result recorded on the root.</returns>
    private async Task TryRootAsync(ProjectGroup group, GroupRoot root, GroupOperation operation, Guid restoreId, CancellationToken token)
    {
        root.Operation = operation;
        root.Failed = false;
        root.CanRestore = false;
        root.Status = "Checking…";
        try
        {
            Check(group, root, operation);
            var branch = await GroupBranches.ReadAsync(root.Path, token);
            if (branch.Length == 0)
            {
                root.Branch = "Plain folder";
                root.Checkpoint = string.Empty;
                root.Status = "Available for references and tasks. Git skipped.";
                return;
            }

            root.Branch = branch;
            var latest = await GroupCheckpoints.LatestAsync(root.Path, group.Id, _hostId, token);
            root.Checkpoint = DescribeCheckpoint(latest);
            root.CanRestore = latest is { IsComplete: true, Paths.Length: > 0 };
            Check(group, root, operation);
            await ApplyAsync(group, root, latest, restoreId, token);
        }
        catch (OperationCanceledException)
        {
            root.Status = "Interrupted. Check this root before retrying.";
            throw;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            root.Failed = true;
            root.Status = error.Message;
        }
    }

    /// <summary>Confirms membership and rejects changes to busy checkouts.</summary>
    /// <param name="group">The reviewed project set.</param>
    /// <param name="root">The root under review.</param>
    /// <param name="operation">The requested operation.</param>
    /// <exception cref="IOException">The group changed or the local node is read-only.</exception>
    private void Check(ProjectGroup group, GroupRoot root, GroupOperation operation)
    {
        if (Saved(root) != group)
        {
            throw new IOException("Group changed. Review the selection again.");
        }

        _ = Resolve(root);
        if (operation == GroupOperation.Inspect)
        {
            return;
        }

        if (!_host.AllowsLocalEdits)
        {
            throw new IOException("Grant local write access before changing this project.");
        }

        _main.RequireIdleRoot(root.Id, root.Path, _hostId);
    }

    /// <summary>Runs a Git or recovery operation on the validated checkout.</summary>
    /// <param name="group">The reviewed group.</param>
    /// <param name="root">The current repository.</param>
    /// <param name="latest">The observed checkpoint, if present.</param>
    /// <param name="restoreId">The approved recovery identity.</param>
    /// <param name="token">Stops the action.</param>
    /// <returns>The pending action.</returns>
    /// <exception cref="IOException">A branch change would strand a pending checkpoint.</exception>
    private async Task ApplyAsync(ProjectGroup group, GroupRoot root, TurnCheckpoint? latest, Guid restoreId, CancellationToken token)
    {
        switch (root.Operation)
        {
            case GroupOperation.Align:
                {
                    if (latest is { IsComplete: false } && root.Branch != group.Branch)
                    {
                        throw new IOException("Seal the pending checkpoint before switching branches.");
                    }

                    await GroupBranches.AlignAsync(root.Path, group.Branch, token);
                    root.Branch = group.Branch;
                    root.Status = "Branch aligned.";
                    await Resolve(root).RefreshAsync();
                    return;
                }

            case GroupOperation.Begin:
                {
                    await GroupCheckpoints.BeginAsync(root.Path, group.Id, _hostId, token);
                    root.Status = "Baseline captured.";
                    break;
                }

            case GroupOperation.Seal:
                {
                    await GroupCheckpoints.SealAsync(root.Path, group.Id, _hostId, token);
                    root.Status = "Checkpoint sealed.";
                    break;
                }

            case GroupOperation.Restore:
                {
                    await RecoverAsync(group, root, latest, restoreId, token);
                    return;
                }

            default:
                {
                    root.Status = "Repository available.";
                    return;
                }
        }

        root.Operation = GroupOperation.Inspect;
        var captured = await GroupCheckpoints.LatestAsync(root.Path, group.Id, _hostId, token);
        root.Checkpoint = DescribeCheckpoint(captured);
        root.CanRestore = captured is { IsComplete: true, Paths.Length: > 0 };
    }

    /// <summary>Shows the exact recovery scope before rechecking and applying it.</summary>
    /// <param name="group">The reviewed group.</param>
    /// <param name="root">The selected root.</param>
    /// <param name="latest">The latest checkpoint.</param>
    /// <param name="restoreId">The approved recovery identity, or empty for a preview.</param>
    /// <param name="token">Stops before writing.</param>
    /// <returns>The review or restore.</returns>
    /// <exception cref="IOException">There is no sealed checkpoint with changed files.</exception>
    private async Task RecoverAsync(ProjectGroup group, GroupRoot root, TurnCheckpoint? latest, Guid restoreId, CancellationToken token)
    {
        if (latest is not { IsComplete: true, Paths.Length: > 0 })
        {
            throw new IOException("This root has no sealed changes to restore.");
        }

        if (restoreId != Guid.Empty)
        {
            await GroupCheckpoints.RestoreAsync(root.Path, group.Id, _hostId, restoreId, true, token);
            root.CanRestore = false;
            root.Status = "Files restored. Check the index and open editors.";
            await Resolve(root).RefreshAsync();
            return;
        }

        await GroupCheckpoints.RestoreAsync(root.Path, group.Id, _hostId, latest.Id, false, token);
        var paths = string.Join(Environment.NewLine, latest.Paths);
        var text = $"{root.Path}\n{root.Branch}\n\nRestore the following files, removing files created since capture? Git history, staging and other roots stay unchanged.\n\n{paths}";
        root.Status = "Recovery preview checked.";
        Confirm.Ask($"Restore {root.Name}?", text, "Restore files", () => _ = RunAsync(group, [root], GroupOperation.Restore, latest.Id));
    }
}
