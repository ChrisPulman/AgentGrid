// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Describes why an agent refused a call.</summary>
/// <param name="Code">The number of the error.</param>
/// <param name="Message">The agent's words.</param>
internal sealed record AcpError(long Code, string Message)
{
    /// <summary>The number that asks for a sign-in.</summary>
    public const int SignInNeeded = -32_000;

    /// <summary>The number some agents use when a quota is used up.</summary>
    private const int QuotaReached = -32_003;

    /// <summary>What agents say when a limit is reached.</summary>
    private static readonly string[] _limitWords = ["usage limit", "rate limit", "quota", "too many requests", "out of credits", "insufficient credits"];

    /// <summary>Gets a value indicating whether the account has reached a limit.</summary>
    public bool IsLimit => Code == QuotaReached || Array.Exists(_limitWords, word => Message.Contains(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>Describes the error for a person.</summary>
    /// <param name="signIn">The command that signs in.</param>
    /// <returns>The description.</returns>
    internal string Describe(string signIn)
    {
        var message = Message.Length > 0 ? Message : $"The agent gave error {Code}.";
        return Code == SignInNeeded ? $"{message} If the agent is not signed in on this node, run: {signIn}" : message;
    }

    /// <summary>Turns the error into the end of a run.</summary>
    /// <param name="signIn">The command that signs in.</param>
    /// <returns>The end.</returns>
    internal RunOutcome End(string signIn) => IsLimit ? new(RunFailure.UsageLimit, Message, 0) : RunOutcome.Failure(Describe(signIn));
}
