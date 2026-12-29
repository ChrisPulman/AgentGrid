// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Memory;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Limits public text transferred to a fresh provider session.</summary>
internal static class ConversationContext
{
    /// <summary>The maximum length of an entire transfer, including omission notices.</summary>
    internal const int MaxHistory = 40_000;

    /// <summary>Counts the omission notice within the budget and keeps Unicode pairs intact.</summary>
    /// <param name="history">Reviewed public text.</param>
    /// <param name="budget">Available characters.</param>
    /// <returns>The most recent context and any omission notice.</returns>
    internal static string LimitHistory(string history, int budget = MaxHistory)
    {
        const string notice = "Earlier context omitted\n";
        if (budget < notice.Length)
        {
            return string.Empty;
        }

        if (history.Length <= budget)
        {
            return history;
        }

        var start = history.Length - budget + notice.Length;
        if (start < history.Length && char.IsLowSurrogate(history[start]))
        {
            start++;
        }

        return string.Concat(notice, history.AsSpan(start));
    }

    /// <summary>Only transfer public progress. The scheduler already owns the plan and its approvals.</summary>
    /// <param name="text">The provider answer.</param>
    /// <returns>Screened prose before any complete or interrupted delegation block.</returns>
    internal static string Progress(string text)
    {
        var screened = SafeHistory(text);
        var start = screened.IndexOf(PlanParser.Fence, StringComparison.Ordinal);
        return start < 0 ? screened : screened[..start].TrimEnd();
    }

    /// <summary>Withholds a whole message if it contains a recognized credential.</summary>
    /// <param name="text">The source message.</param>
    /// <returns>The safe text or an omission marker.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static string SafeHistory(string text) => MemoryCore.ContainsSecret(text) ? "[Sensitive message omitted]" : text;
}
