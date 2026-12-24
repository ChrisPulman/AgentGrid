// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>States how an agent's turn ended.</summary>
/// <param name="Reason">Why the turn failed.</param>
/// <param name="Message">What went wrong, or an empty string.</param>
/// <param name="ResetsAt">When the account has usage left again, in Unix seconds, or zero when that is not known.</param>
internal readonly record struct RunOutcome(RunFailure Reason, string Message, long ResetsAt)
{
    /// <summary>Gets the outcome of a finished turn.</summary>
    public static RunOutcome Success => new(RunFailure.None, string.Empty, 0);

    /// <summary>Gets why the account has no usage left when that ended the turn.</summary>
    public AccountState Account { get; init; }

    /// <summary>Creates the outcome of a failed turn.</summary>
    /// <param name="message">What went wrong.</param>
    /// <returns>The outcome.</returns>
    internal static RunOutcome Failure(string message) => new(RunFailure.Agent, message, 0);

    /// <summary>Creates the outcome of a turn that ended because the account has no usage left.</summary>
    /// <param name="message">What the agent said.</param>
    /// <param name="state">Why there is none.</param>
    /// <param name="resetsAt">When there is some again, in Unix seconds, or zero when that is not known.</param>
    /// <returns>The outcome.</returns>
    internal static RunOutcome NoUsage(string message, AccountState state, long resetsAt) => new(RunFailure.UsageLimit, message, resetsAt) { Account = state };
}
