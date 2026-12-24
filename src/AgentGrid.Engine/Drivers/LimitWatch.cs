// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Remembers what an agent said about its account's usage limit during a turn.</summary>
internal sealed class LimitWatch
{
    /// <summary>A window that is fully used.</summary>
    private const long Full = 100;

    /// <summary>Gets a value indicating whether the limit was reached.</summary>
    public bool IsReached { get; private set; }

    /// <summary>Gets when the account has usage left again, in Unix seconds, or zero when that is not known.</summary>
    public long ResetsAt { get; private set; }

    /// <summary>Gets when the account has usage left again, or the default value when it has some now.</summary>
    public DateTimeOffset LimitedUntil => ResetsAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(ResetsAt) : default;

    /// <summary>Reads Claude's report about the limit.</summary>
    /// <param name="report">The report.</param>
    internal void ReadClaude(JsonCursor report)
    {
        IsReached = report["status"u8].Is("rejected"u8);
        ResetsAt = IsReached ? report["resetsAt"u8].GetInt64() : 0;
    }

    /// <summary>Reads the state of a Codex account.</summary>
    /// <param name="limits">The state.</param>
    internal void ReadCodex(JsonCursor limits)
    {
        IsReached = limits["rateLimitReachedType"u8].Exists;
        ResetsAt = 0;
        ReadWindow(limits["primary"u8]);
        ReadWindow(limits["secondary"u8]);
    }

    /// <summary>Turns a failed turn into the right outcome.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="isLimit">Whether the failure itself names the limit.</param>
    /// <returns>The outcome.</returns>
    internal RunOutcome Fail(string message, bool isLimit) =>
        isLimit || IsReached ? new(RunFailure.UsageLimit, message, ResetsAt) : RunOutcome.Failure(message);

    /// <summary>Reads one window of a Codex account.</summary>
    /// <param name="window">The window.</param>
    private void ReadWindow(JsonCursor window)
    {
        if (window["usedPercent"u8].GetInt64() < Full)
        {
            return;
        }

        IsReached = true;
        ResetsAt = Math.Max(ResetsAt, window["resetsAt"u8].GetInt64());
    }
}
