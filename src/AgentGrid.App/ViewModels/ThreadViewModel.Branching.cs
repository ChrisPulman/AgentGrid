// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Provides independent conversation experiments.</summary>
internal sealed partial class ThreadViewModel
{
    /// <summary>Gets or sets the durable source link.</summary>
    public ConversationBranch? Origin { get; set; }

    /// <summary>Gets the branching controls.</summary>
    public BranchViewModel Branching => field ??= new(this);

    /// <summary>Lists the retained request turns in display order.</summary>
    /// <returns>The selectable turns.</returns>
    internal BranchTurn[] ListBranchTurns()
    {
        var turns = new List<BranchTurn>();
        var seen = new HashSet<Guid>();
        foreach (var entry in _entries)
        {
            if (entry.Summary is { } summary && !entry.Restarts && seen.Add(summary.RunId))
            {
                turns.Add(new(summary.RunId, summary.Prompt));
            }
        }

        return [.. turns];
    }

    /// <summary>Copies visible requests and answers through a selected turn, without sessions or approvals.</summary>
    /// <param name="taskId">The last turn to include.</param>
    /// <returns>The bounded context.</returns>
    /// <exception cref="InvalidOperationException">The turn is no longer present.</exception>
    internal string CreateBranchHistory(Guid taskId)
    {
        var entries = CaptureBranchEntries(taskId);
        var retained = Restore(new(entries, true, Guid.Empty, false, string.Empty, null), static (_, _) => { }, _owner)!;
        var text = new StringBuilder(Origin?.History);
        foreach (var item in retained.Main.Items)
        {
            if (item.IsRequest || item.Kind is ItemKind.Answer or ItemKind.Code or ItemKind.Heading)
            {
                _ = text.Append(item.IsRequest ? "User\n" : "Answer\n").Append(item.Text).AppendLine().AppendLine();
            }
        }

        var history = text.ToString();
        return history.Length <= MaxHistory ? history : $"Earlier context omitted\n{history[^MaxHistory..]}";
    }

    /// <summary>Selects only public answer events through a source turn.</summary>
    /// <param name="taskId">The source turn.</param>
    /// <returns>The retained prefix.</returns>
    /// <exception cref="InvalidOperationException">The turn no longer exists.</exception>
    private SavedConversationEntry[] CaptureBranchEntries(Guid taskId)
    {
        var entries = new List<SavedConversationEntry>();
        var found = false;
        foreach (var entry in _entries)
        {
            if (entry.Summary is { } summary)
            {
                if (found && summary.RunId != taskId)
                {
                    break;
                }

                found |= summary.RunId == taskId;
            }

            if (entry.Summary is not null || (entry.Kind == FeedKind.Answer && entry.Lane.Lane == 0))
            {
                entries.Add(entry);
            }
        }

        if (!found)
        {
            throw new InvalidOperationException("The selected turn is no longer available.");
        }

        return [.. entries];
    }
}
