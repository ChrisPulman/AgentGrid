// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews local changes and runs independently retriable operations.</summary>
internal sealed partial class ProjectGroupManager
{
    /// <summary>Reads current branches and retained checkpoints.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Refresh() => Request(GroupOperation.Inspect);

    /// <summary>Reviews branch creation or switching in every repository.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Align() => Request(GroupOperation.Align);

    /// <summary>Reviews the capture of project file baselines.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Begin() => Request(GroupOperation.Begin);

    /// <summary>Reviews recording the completed versions.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Seal() => Request(GroupOperation.Seal);

    /// <summary>Previews recovery in a single root.</summary>
    /// <param name="root">The selected repository.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Restore(GroupRoot root) => Request(GroupOperation.Restore, root);

    /// <summary>Repeats the failed action only on the chosen root.</summary>
    /// <param name="root">The failed root.</param>
    internal void Retry(GroupRoot root)
    {
        if (root.Failed)
        {
            Request(root.Operation, root);
        }
    }

    /// <summary>Stops the current operation without rolling back completed roots.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Cancel() => _cancel?.Cancel();

    /// <summary>Checks membership and captures an exact list of reviewed roots.</summary>
    /// <param name="operation">The requested action.</param>
    /// <param name="one">A single member for recovery or retry.</param>
    /// <exception cref="IOException">Branch alignment requires a saved branch.</exception>
    private void Request(GroupOperation operation, GroupRoot? one = null)
    {
        if (Busy || Confirm.IsOpen)
        {
            return;
        }

        try
        {
            var group = Saved(one);
            var roots = one is null ? Array.FindAll(Roots, static root => root.Included) : [one];
            if (operation is GroupOperation.Inspect or GroupOperation.Restore)
            {
                _ = RunAsync(group, roots, operation);
                return;
            }

            var message = operation switch
            {
                GroupOperation.Align when group.Branch.Length == 0 => throw new IOException("Enter and save a shared branch first."),
                GroupOperation.Align => $"Switch to {group.Branch} or create it from each clean root’s HEAD. Existing commits stay on their branches.",
                GroupOperation.Begin => "Save the current files, including eligible uncommitted edits. Seal before switching branches or committing.",
                _ => "Record changes since capture. Stop all external writers before sealing.",
            };
            var list = string.Join(Environment.NewLine, Array.ConvertAll(roots, static root => $"{root.Name} · {root.Path}"));
            var text = $"{message}\n\n{list}\n\nPlain folders skip Git operations. Each repository changes independently. A failure leaves earlier results in place.";
            Confirm.Ask($"Continue with {group.Name}?", text, "Continue", () => _ = RunAsync(group, roots, operation));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = error.Message;
        }
    }

    /// <summary>Runs the reviewed sequence, retaining independent failure and retry state.</summary>
    /// <param name="group">The saved identity.</param>
    /// <param name="roots">The selected members.</param>
    /// <param name="operation">The requested action.</param>
    /// <param name="restoreId">The exact checkpoint confirmed for recovery.</param>
    /// <returns>The sequence.</returns>
    private async Task RunAsync(ProjectGroup group, GroupRoot[] roots, GroupOperation operation, Guid restoreId = default)
    {
        if (Busy)
        {
            return;
        }

        using var source = new CancellationTokenSource();
        _cancel = source;
        Busy = true;
        var failed = 0;
        try
        {
            foreach (var root in roots)
            {
                source.Token.ThrowIfCancellationRequested();
                Status = $"Checking {root.Name}…";
                await TryRootAsync(group, root, operation, restoreId, source.Token);
                if (root.Failed)
                {
                    failed++;
                }
            }

            Status = failed == 0 ? "Review the result for each project below." : $"{failed} of {roots.Length} need attention. Resolve the problem and retry the affected root.";
        }
        catch (OperationCanceledException)
        {
            Status = "Stopped. Completed changes remain in place. Refresh before continuing.";
        }
        finally
        {
            _cancel = null;
            Busy = false;
        }
    }
}
