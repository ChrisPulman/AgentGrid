// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Recognizes from the words of an agent that its account has no usage left.</summary>
internal static class UsageWords
{
    /// <summary>What an agent says when its servers are busy, which has nothing to do with the account.</summary>
    private const string BusyServer = "not your usage limit";

    /// <summary>What systems say when a disk is full for a user.</summary>
    private static readonly string[] _fullDisk = ["disk quota", "disc quota", "os error 122"];

    /// <summary>What agents say when somebody has to pay or to raise a limit.</summary>
    private static readonly string[] _credits =
    [
        "credit balance", "out of credits", "out of usage credits", "insufficient credit", "insufficient_quota", "insufficient balance", "insufficient funds",
        "credits ran out", "run out of credits", "no credits", "all available credits", "spend limit", "spending limit", "payment required",
        "out of your ai credits", "out of your included ai credits",
    ];

    /// <summary>What agents say when a limit is reached that goes away by itself.</summary>
    private static readonly string[] _limits =
        ["usage limit", "rate limit", "rate-limited", "quota", "too many requests", "premium request", "session limit", "weekly limit", "monthly limit"];

    /// <summary>Checks whether the servers of an agent are busy, which has nothing to do with the account.</summary>
    /// <param name="message">What the agent said.</param>
    /// <returns>Whether they are.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsServerBusy(string message) => message.Contains(BusyServer, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a failure.</summary>
    /// <param name="message">What the agent said.</param>
    /// <returns>What it says about the account.</returns>
    internal static AccountState Read(string message)
    {
        if (IsServerBusy(message) || HasAny(message, _fullDisk))
        {
            return AccountState.Unknown;
        }

        if (HasAny(message, _credits))
        {
            return AccountState.NoCredits;
        }

        return HasAny(message, _limits) ? AccountState.UsedUpForNow : AccountState.Unknown;
    }

    /// <summary>Checks whether a text has one of several phrases.</summary>
    /// <param name="message">The text.</param>
    /// <param name="phrases">The phrases.</param>
    /// <returns>Whether it has one.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool HasAny(string message, string[] phrases) => Array.Exists(phrases, phrase => message.Contains(phrase, StringComparison.OrdinalIgnoreCase));
}
