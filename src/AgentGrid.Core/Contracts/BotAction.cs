// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Operations on a persistent bot.</summary>
internal enum BotAction
{
    /// <summary>Read accessible bots.</summary>
    List = 0,

    /// <summary>Approve a fresh identity.</summary>
    Create = 1,

    /// <summary>Invoke the fixed task.</summary>
    Run = 2,

    /// <summary>Cancel the active run for a human to continue.</summary>
    TakeOver = 3,

    /// <summary>Disable future runs and stop any active work.</summary>
    Revoke = 4,
}
