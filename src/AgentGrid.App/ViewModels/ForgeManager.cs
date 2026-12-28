// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Coordinates the selected node's change list, stack and inspection.</summary>
/// <param name="execute">Executes commands at the pinned project location.</param>
/// <param name="prepare">Opens a new unsent task with a reviewed prompt.</param>
internal sealed partial class ForgeManager(Func<ProjectCommand, Task<ProjectAnswer>> execute, Action<string> prepare) : ViewModel
{
    /// <summary>Gets the active node and account's repository.</summary>
    public ForgeTarget? Target { get; private set => Set(ref field, value); }

    /// <summary>Gets the strategies supported by the current service.</summary>
    public string[] Methods { get; private set => Set(ref field, value); } = ProjectViewModel.MergeMethods;

    /// <summary>Gets the open changes.</summary>
    public ForgeChange[] Changes { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets the currently inspected change.</summary>
    public ForgeReview? Review { get; private set => Set(ref field, value); }

    /// <summary>Gets the navigable stack around the current change.</summary>
    public ForgeChange[] Related { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the selected check or review conversation.</summary>
    public ForgeSignal? Signal { get; set => Set(ref field, value); }

    /// <summary>Gets the active operation or latest result.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Connecting to the selected node…";

    /// <summary>Gets the authenticated destination.</summary>
    public string Destination { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the current review heading.</summary>
    public string Heading { get; private set => Set(ref field, value); } = "Select a change to inspect it.";

    /// <summary>Gets whether review actions are available.</summary>
    public bool Inspected { get; private set => Set(ref field, value); }

    /// <summary>Gets whether a merge can be proposed.</summary>
    public bool CanMerge { get; private set => Set(ref field, value); }

    /// <summary>Gets whether the node is processing a request.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets the confirmation surface for all writes.</summary>
    public ConfirmViewModel Confirm { get; } = new();

    /// <summary>Refreshes the account and list without reusing an older inspection.</summary>
    /// <returns>The list read.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RefreshAsync() => RunAsync(async () =>
    {
        ClearReview();
        Target = null;
        Destination = string.Empty;
        Changes = [];
        Publication = null;
        var answer = await execute(new(ProjectAction.ForgeList, string.Empty));
        Target = answer.Forge ?? throw new IOException("Update the selected node to review change requests.");
        Destination = $"{Target.Host}/{Target.Repository}  ·  @{Target.Account}";
        Methods = Target.GitLab ? ["merge", "squash"] : ProjectViewModel.MergeMethods;
        Method = Methods[0];
        Changes = answer.Changes;
        Status = Changes.Length == 0 ? "No open changes. Use Publish to propose a branch." : $"{Changes.Length} open changes returned.";
    });

    /// <summary>Reads the current details of a change in the open list or its stack.</summary>
    /// <param name="change">Selected change.</param>
    /// <returns>The inspection.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InspectAsync(ForgeChange change) => RunAsync(async () =>
    {
        ClearReview();
        var answer = await execute(new(ProjectAction.ForgeRead, string.Empty) { Forge = Target, Number = change.Number });
        var review = answer.Inspection ?? throw new IOException("Refresh the open changes.");
        if (review.Change != change)
        {
            throw new IOException("The change has moved since listing. Refresh and select it again.");
        }

        Review = review;
        Related = ForgeStack.Related(Changes, change);
        Heading = $"#{change.Number}  {change.Title}";
        Signal = Array.Find(review.Signals, static item => item.Failed) ?? Array.Find(review.Signals, static _ => true);
        CanMerge = review.Gate.Length == 0 && !change.Draft && !change.Fork && !Array.Exists(review.Signals, static item => item.Failed && item.State != "optional");
        Inspected = true;
        Status = review.Gate.Length != 0 ? review.Gate : $"{review.Signals.Length} checks and discussions · {Related.Length} related changes";
    });

    /// <summary>Clears every action bound to an outdated review.</summary>
    private void ClearReview()
    {
        Review = null;
        Signal = null;
        Related = [];
        Heading = "Select a change to inspect it.";
        Inspected = false;
        CanMerge = false;
    }

    /// <summary>Serializes work and surfaces errors without resubmitting writes.</summary>
    /// <param name="operation">The selected command.</param>
    /// <returns>The pending operation.</returns>
    private async Task RunAsync(Func<Task> operation)
    {
        if (Busy || Confirm.IsOpen)
        {
            return;
        }

        Busy = true;
        Status = "Waiting for the selected node…";
        try
        {
            await operation();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = error.Message;
        }
        finally
        {
            Busy = false;
        }
    }
}
