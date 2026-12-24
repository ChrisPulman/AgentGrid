// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Tells whether the account of an agent has usage left.</summary>
internal enum AccountState
{
    /// <summary>Nothing speaks against the account.</summary>
    Unknown = 0,

    /// <summary>The agent said that the account has usage left.</summary>
    Ready = 1,

    /// <summary>The usage is used up, and the agent said until when.</summary>
    UsedUp = 2,

    /// <summary>The usage is used up, but the agent did not say until when. It gets another try after a while.</summary>
    UsedUpForNow = 3,

    /// <summary>The credits are used up or the spend limit is reached. Only a person can change that.</summary>
    NoCredits = 4,
}
