// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Remembers what an agent said about its account's usage limit during a turn.</summary>
internal sealed class LimitWatch
{
    /// <summary>A window that is fully used.</summary>
    private const long Full = 100;

    /// <summary>The short window of a Codex account: whether it is fully used, and until when.</summary>
    private (bool IsFull, long ResetsAt) _primary;

    /// <summary>The long window of a Codex account.</summary>
    private (bool IsFull, long ResetsAt) _secondary;

    /// <summary>Why Codex stopped the account.</summary>
    private (bool IsPlan, bool IsStopped, bool NeedsMoney) _reason;

    /// <summary>Whether a limit for the costs is reached.</summary>
    private bool _isSpent;

    /// <summary>Whether a Codex account can pay for more than its plan.</summary>
    private bool _hasCredits;

    /// <summary>Whether credits pay for the work when the plan is used up.</summary>
    private bool _isPaid;

    /// <summary>Gets what the agent said about the account.</summary>
    public AccountState State { get; private set; }

    /// <summary>Gets when the account has usage left again, in Unix seconds, or zero when that is not known.</summary>
    public long ResetsAt { get; private set; }

    /// <summary>Gets when the account has usage left again, or the default value when it has some now or the time is not known.</summary>
    public DateTimeOffset LimitedUntil => ResetsAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(ResetsAt) : default;

    /// <summary>Reads Claude's report about the limit.</summary>
    /// <param name="report">The report.</param>
    internal void ReadClaude(JsonCursor report)
    {
        // A plan that is used up does not matter while the account pays for more.
        var isReached = report["status"u8].Is("rejected"u8) && report["isUsingOverage"u8].Token != JsonTokenType.True;
        ResetsAt = isReached ? report["resetsAt"u8].GetInt64() : 0;

        // Without a time it can be one model that needs credits, so the account gets another try soon.
        Set(isReached, needsMoney: false);
    }

    /// <summary>Reads why Claude did not answer.</summary>
    /// <param name="error">The kind of error of an answer, which most answers do not have.</param>
    internal void ReadClaudeError(JsonCursor error)
    {
        if (error.Is("billing_error"u8))
        {
            Set(isReached: true, needsMoney: true);
        }
    }

    /// <summary>Reads the state of a Codex account. During a turn Codex leaves out what it does not know, which stays as it was.</summary>
    /// <param name="limits">The state.</param>
    internal void ReadCodex(JsonCursor limits)
    {
        _primary = ReadWindow(limits["primary"u8], _primary);
        _secondary = ReadWindow(limits["secondary"u8], _secondary);
        var isFull = _primary.IsFull || _secondary.IsFull;
        ReadReason(limits["rateLimitReachedType"u8], hasUsage: limits["primary"u8].Exists && !isFull);
        ReadMoney(limits["spendControlReached"u8], limits["credits"u8]);

        // Credits pay for the work when the plan is used up, unless somebody has set a limit for them.
        var isStopped = _isSpent || _reason.IsStopped;
        _isPaid = !isStopped && _hasCredits;
        ResetsAt = _reason.NeedsMoney || _isPaid ? 0 : Math.Max(_primary.ResetsAt, _secondary.ResetsAt);
        Set(isStopped || ((isFull || _reason.IsPlan) && !_isPaid), _reason.NeedsMoney);
    }

    /// <summary>Reads whether the plan of a Codex account has usage left. Only this shows that an account has usage again.</summary>
    /// <param name="isAllowed">The answer, which older versions do not give.</param>
    internal void ReadCodexPermission(JsonCursor isAllowed)
    {
        if (isAllowed.Token == JsonTokenType.False && !_isPaid)
        {
            Set(isReached: true, State == AccountState.NoCredits);
        }
        else if (isAllowed.Token is JsonTokenType.True or JsonTokenType.False && State == AccountState.Unknown)
        {
            State = AccountState.Ready;
        }
    }

    /// <summary>Turns a failed turn into the right outcome.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="named">What the failure itself says about the account.</param>
    /// <returns>The outcome.</returns>
    internal RunOutcome Fail(string message, AccountState named = AccountState.Unknown)
    {
        // Claude reports a busy server like a limit, and only its words tell them apart.
        if (UsageWords.IsServerBusy(message))
        {
            return RunOutcome.Failure(message);
        }

        // What the agent reported is worth more than its words.
        var state = State is AccountState.Unknown or AccountState.Ready ? UsageWords.Read(message) : State;
        state = named == AccountState.Unknown || state is AccountState.UsedUp or AccountState.NoCredits ? state : named;
        return state == AccountState.Unknown ? RunOutcome.Failure(message) : RunOutcome.NoUsage(message, state, ResetsAt);
    }

    /// <summary>Checks whether Codex stopped because the credits are used up.</summary>
    /// <param name="reason">What Codex says.</param>
    /// <returns>Whether it did.</returns>
    private static bool NeedsCredits(JsonCursor reason) => reason.Is("workspace_owner_credits_depleted"u8) || reason.Is("workspace_member_credits_depleted"u8);

    /// <summary>Checks whether a Codex account can pay for more than its plan.</summary>
    /// <param name="credits">The credits.</param>
    /// <returns>Whether it can.</returns>
    private static bool HasCredits(JsonCursor credits) => credits["hasCredits"u8].Token == JsonTokenType.True || credits["unlimited"u8].Token == JsonTokenType.True;

    /// <summary>Reads one window of a Codex account.</summary>
    /// <param name="window">The window.</param>
    /// <param name="known">What was known before.</param>
    /// <returns>Whether it is fully used, and until when.</returns>
    private static (bool IsFull, long ResetsAt) ReadWindow(JsonCursor window, (bool IsFull, long ResetsAt) known)
    {
        if (!window.Exists)
        {
            return known;
        }

        return window["usedPercent"u8].GetInt64() < Full ? default : (true, window["resetsAt"u8].GetInt64());
    }

    /// <summary>Reads what pays for the work beyond the plan.</summary>
    /// <param name="spent">Whether a limit for the costs is reached.</param>
    /// <param name="credits">The credits.</param>
    private void ReadMoney(JsonCursor spent, JsonCursor credits)
    {
        _isSpent = spent.Exists ? spent.Token == JsonTokenType.True : _isSpent;
        _hasCredits = credits.Exists ? HasCredits(credits) : _hasCredits;
    }

    /// <summary>Reads why Codex stopped the account.</summary>
    /// <param name="reason">What Codex says, which is nothing when it has not stopped it or does not know.</param>
    /// <param name="hasUsage">Whether the same report shows that the plan has usage left.</param>
    private void ReadReason(JsonCursor reason, bool hasUsage)
    {
        if (reason.Exists)
        {
            var isPlan = reason.Is("rate_limit_reached"u8);
            _reason = (isPlan, !isPlan, NeedsCredits(reason));
            return;
        }

        _reason.IsPlan &= !hasUsage;
    }

    /// <summary>Remembers the state of the account.</summary>
    /// <param name="isReached">Whether the usage is used up.</param>
    /// <param name="needsMoney">Whether somebody has to top the account up.</param>
    private void Set(bool isReached, bool needsMoney)
    {
        if (!isReached)
        {
            State = AccountState.Unknown;
            return;
        }

        if (ResetsAt > 0)
        {
            State = AccountState.UsedUp;
            return;
        }

        State = needsMoney ? AccountState.NoCredits : AccountState.UsedUpForNow;
    }
}
