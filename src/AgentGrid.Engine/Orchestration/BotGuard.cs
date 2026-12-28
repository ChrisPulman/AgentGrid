// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Restricts persistent bot tasks to the Master that created their policy.</summary>
internal static class BotGuard
{
    /// <summary>Checks the authenticated caller against the retained task owner.</summary>
    /// <param name="state">The retained task.</param>
    /// <param name="master">Authenticated local credential hash.</param>
    /// <returns>Whether ordinary task controls are permitted.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Allows(TaskState state, string master) =>
        state.Request.BotId == Guid.Empty || (!string.IsNullOrEmpty(master) && state.MemoryMaster.Length > 0 && Secrets.AreEqual(master, state.MemoryMaster));

    /// <summary>Stops interrupted bot work before a node can recover it automatically.</summary>
    /// <param name="state">Persisted task checkpoint.</param>
    /// <returns>Whether this checkpoint belongs to a bot.</returns>
    internal static bool Recover(TaskState state)
    {
        if (state.Request.BotId == Guid.Empty)
        {
            return false;
        }

        state.SetQueue([]);
        if (!state.IsFinished)
        {
            state.IsFinished = true;
            state.End = new(RunPhase.Cancelled, RunFailure.None, "Bot run interrupted by node restart. Review its policy and start a new run.");
        }

        return true;
    }
}
