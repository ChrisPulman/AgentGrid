// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Requires a fresh remote inspection, typed branch and final approval for a rewritten push.</summary>
internal sealed partial class GitReviewManager
{
    /// <summary>The single-use inspection of origin.</summary>
    private ReviewLease? _lease;

    /// <summary>Gets the reviewed branch and object identities.</summary>
    public string LeaseDetails { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the user-entered destination branch.</summary>
    public string Confirmation
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(CanPush));
            if (_lease is null)
            {
                return;
            }

            Status = CanPush ? "Branch confirmed. Review the push before continuing." : "Type the exact branch name to continue.";
        }
    } = string.Empty;

    /// <summary>Gets whether the reviewed branch has been confirmed exactly.</summary>
    public bool CanPush => _lease is { } lease && Confirmation == lease.Branch;

    /// <summary>Inspects the configured remote without updating local tracking references.</summary>
    /// <returns>The live branch inspection.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InspectLeaseAsync() => RunAsync(async token =>
    {
        ClearLease();
        RequireWrite();
        _lease = await ReviewLeases.PreviewAsync(Root, token);
        LeaseDetails = $"{_lease.Destination}\nBranch  {_lease.Branch}\nRemote  {_lease.RemoteHead}\nLocal   {_lease.LocalHead}\n\n{_lease.Summary}";
        Status = "Review the destination and type the exact branch to enable confirmation.";
    });

    /// <summary>Confirms the destructive operation without allowing fallback to a plain force push.</summary>
    internal void Push()
    {
        if (!CanPush || _lease is not { } lease)
        {
            Status = "Inspect origin and type the exact branch name first.";
            return;
        }

        var text = $"{Root}\n{LeaseDetails}\n\nThis rewrites remote history. Other collaborators may lose access to commits on this branch.";
        Confirm.Ask($"Rewrite {lease.Branch} on origin?", text, "Push with lease", () => _ = RunAsync(async token =>
        {
            RequireWrite();
            if (!ReferenceEquals(_lease, lease) || !CanPush)
            {
                throw new IOException("The review changed. Inspect the remote again.");
            }

            ClearLease();
            await ReviewLeases.PushAsync(Root, lease, token);
            Status = $"Updated origin/{lease.Branch} with the reviewed lease.";
            await _project.RefreshAsync();
        }));
    }

    /// <summary>Invalidates the current remote selection.</summary>
    private void ClearLease()
    {
        _lease = null;
        Confirmation = string.Empty;
        LeaseDetails = string.Empty;
        Raise(nameof(CanPush));
    }
}
