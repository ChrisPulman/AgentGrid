// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;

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
    /// <param name="includeOrigin">Whether to include history inherited from the source thread.</param>
    /// <returns>The bounded context.</returns>
    /// <exception cref="InvalidOperationException">The turn is no longer present.</exception>
    internal string CreateBranchHistory(Guid taskId, bool includeOrigin = true)
    {
        var text = new StringBuilder(HistoryPrefix(includeOrigin));
        var answer = new StringBuilder();
        var found = false;
        foreach (var entry in _entries)
        {
            if (entry.Summary is { } summary)
            {
                AppendAnswer(text, answer);
                if (found && summary.RunId != taskId)
                {
                    break;
                }

                found |= summary.RunId == taskId;
                if (!entry.Restarts)
                {
                    _ = text.Append("User\n").Append(ConversationContext.SafeHistory(summary.Prompt)).AppendLine().AppendLine();
                }
            }
            else if (entry.Lane.Lane == 0)
            {
                AppendPublicEvent(text, answer, entry);
            }
        }

        if (!found)
        {
            throw new InvalidOperationException("The selected turn is no longer available.");
        }

        AppendAnswer(text, answer);
        return ConversationContext.LimitHistory(text.ToString());
    }

    /// <summary>Collects only public answer chunks and user steering messages.</summary>
    /// <param name="text">The public transcript.</param>
    /// <param name="answer">The current answer.</param>
    /// <param name="entry">One main-lane event.</param>
    private static void AppendPublicEvent(StringBuilder text, StringBuilder answer, SavedConversationEntry entry)
    {
        if (entry.Kind == FeedKind.Answer)
        {
            _ = answer.Append(entry.Text);
        }
        else if (entry.Kind == FeedKind.Activity && entry.Activity is { Title: RunActivity.UserMessage } steer)
        {
            AppendAnswer(text, answer);
            _ = text.Append("User\n").Append(ConversationContext.SafeHistory(steer.Detail)).AppendLine().AppendLine();
        }
    }

    /// <summary>Checks the complete streamed reply before splitting it for display or limiting history.</summary>
    /// <param name="text">The public transcript.</param>
    /// <param name="answer">All chunks of one answer.</param>
    private static void AppendAnswer(StringBuilder text, StringBuilder answer)
    {
        if (answer.Length == 0)
        {
            return;
        }

        _ = text.Append("Answer\n").Append(ConversationContext.SafeHistory(answer.ToString())).AppendLine().AppendLine();
        _ = answer.Clear();
    }

    /// <summary>Returns inherited context only when explicitly included.</summary>
    /// <param name="includeOrigin">Whether to copy source history.</param>
    /// <returns>Safe prefix for a new branch or an empty guest prefix.</returns>
    private string HistoryPrefix(bool includeOrigin) => includeOrigin ? ConversationContext.SafeHistory(Origin?.History ?? string.Empty) : string.Empty;
}
