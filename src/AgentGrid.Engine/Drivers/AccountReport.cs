// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>States whether an agent's account has usage left.</summary>
/// <param name="State">The state. It is unknown when the agent does not say.</param>
/// <param name="ResetsAt">When the account has usage left again, in Unix seconds, or zero when that is not known.</param>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct AccountReport(AccountState State, long ResetsAt)
{
    /// <summary>Gets how much of the limits is used, or null when the agent did not say it.</summary>
    public UsageWindow[]? Usage { get; init; }

    /// <summary>Gets a value indicating whether the account cannot work now.</summary>
    public bool IsEmpty => State is AccountState.UsedUp or AccountState.UsedUpForNow or AccountState.NoCredits;

    /// <summary>Gets when the account has usage left again, or the default value when it has some now or the time is not known.</summary>
    public DateTimeOffset LimitedUntil => ResetsAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(ResetsAt) : default;
}
