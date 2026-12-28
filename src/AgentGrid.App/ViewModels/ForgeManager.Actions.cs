// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Prepares editable details and requires explicit decisions for forge writes.</summary>
internal sealed partial class ForgeManager
{
    /// <summary>Gets whether the composer accepted a task.</summary>
    public bool Prepared { get; private set; }

    /// <summary>Gets or sets the branch used as the publication base.</summary>
    public string Basis
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Publication = null;
            }
        }
    } = string.Empty;

    /// <summary>Gets the pinned branch tips.</summary>
    public ForgeDraft? Publication { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets the proposed title.</summary>
    public string Title { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the proposed description.</summary>
    public string Body { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the selected merge strategy.</summary>
    public string Method { get; set => Set(ref field, value); } = "merge";

    /// <summary>Generates a new proposal using the current checkout.</summary>
    /// <returns>The pinned preview.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task GenerateAsync() => RunAsync(async () =>
    {
        Publication = null;
        var answer = await execute(new(ProjectAction.ForgeGenerate, string.Empty) { Forge = Target, Target = Basis.Trim() });
        Publication = answer.Publication ?? throw new IOException("Could not generate the change details.");
        Title = Publication.Title;
        Body = Publication.Body;
        Status = $"Review {Publication.Branch} → {Publication.Target} and edit the proposed details.";
    });

    /// <summary>Confirms both the push and the request against the reviewed base.</summary>
    internal void Publish()
    {
        if (Publication is not { } draft || string.IsNullOrWhiteSpace(Title))
        {
            Status = "Generate a preview and enter a title first.";
            return;
        }

        var edited = draft with { Title = Title.Trim(), Body = Body };
        var details = $"{Destination}\nPush {edited.Branch} at {edited.Head}\nOpen against {edited.Target} at {edited.Base}\n\n{edited.Title}\n\n{edited.Body}";
        Ask("Push and open a change request?", details, "Push and publish", new(ProjectAction.ForgePublish, string.Empty) { Forge = Target, Publication = edited });
    }

    /// <summary>Confirms a local checkout or remote merge.</summary>
    /// <param name="merge">Whether to write to the remote.</param>
    internal void Apply(bool merge)
    {
        if (Review is not { } review || (merge && !CanMerge))
        {
            Status = "Inspect an eligible change first.";
            return;
        }

        var change = review.Change;
        var details = $"{Destination}\n{Heading}\n{change.Branch} at {change.Head}\nInto {change.Target} at {review.Base}";
        var action = merge ? ProjectAction.ForgeMerge : ProjectAction.ForgeCheckout;
        var title = merge ? $"Merge #{change.Number} using {Method}?" : $"Switch this checkout to {change.Branch}?";
        Ask(title, details, merge ? "Merge on server" : "Check out", new(action, string.Empty) { Forge = Target, Inspection = review, Target = Method });
    }

    /// <summary>Prepares a scoped, unsent task after verifying the selected failure is still present.</summary>
    /// <returns>The prompt preparation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FixAsync() => RunAsync(async () =>
    {
        if (Review is not { } review || Signal is not { } signal || Target is not { } target)
        {
            throw new IOException("Select a failed check or an unresolved discussion.");
        }

        var answer = await execute(new(ProjectAction.ForgeRead, string.Empty) { Forge = target, Number = review.Change.Number });
        if (answer.Inspection is not { } current || current.Change != review.Change || current.Base != review.Base)
        {
            throw new IOException("The change moved. Refresh before preparing a fix.");
        }

        prepare(ForgeStack.FixPrompt(target, current, signal));
        Prepared = true;
        Status = "Fix prepared. Review it in the task composer.";
    });

    /// <summary>Consumes a confirmed command once and clears stale actions even after an uncertain write.</summary>
    /// <param name="title">Confirmation heading.</param>
    /// <param name="details">Exact reviewed destination.</param>
    /// <param name="action">Explicit action.</param>
    /// <param name="command">Pinned parameters.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Ask(string title, string details, string action, ProjectCommand command) =>
        Confirm.Ask(title, details, action, () => _ = RunAsync(async () =>
        {
            ClearReview();
            Publication = null;
            Changes = [];
            var answer = await execute(command);
            Status = $"{answer.Text} Refresh to load the latest changes.";
        }));
}
