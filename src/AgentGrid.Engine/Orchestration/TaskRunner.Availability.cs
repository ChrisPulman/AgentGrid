// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Checks weekly windows only before a new leader action starts.</summary>
internal sealed partial class TaskRunner
{
    /// <summary>The time reserved for a leader action to begin before its window closes.</summary>
    private static readonly TimeSpan MinimumTurnWindow = TimeSpan.FromMinutes(1);

    /// <summary>The bounded polling interval while every selected leader is closed.</summary>
    private static readonly TimeSpan AvailabilityRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>Gets the latest start that leaves a full minute in the selected window.</summary>
    /// <param name="leader">The proposed leader.</param>
    /// <param name="now">The current instant.</param>
    /// <returns>No restriction for an unscheduled node; a past deadline for a closed window.</returns>
    internal static DateTimeOffset? LeaderStartDeadline(NodeProfile leader, DateTimeOffset now) =>
        leader.Availability is { } availability ? availability.AvailableUntil(now)?.Subtract(MinimumTurnWindow) ?? DateTimeOffset.MinValue : null;

    /// <summary>Checks whether a new turn has at least one minute left.</summary>
    /// <param name="leader">The proposed leader.</param>
    /// <param name="now">The current instant.</param>
    /// <returns>Whether a new turn may start.</returns>
    internal static bool CanStartLeader(NodeProfile leader, DateTimeOffset now) =>
        LeaderStartDeadline(leader, now) is not { } deadline || now <= deadline;

    /// <summary>Waits for an eligible leader without interrupting actions already running.</summary>
    /// <param name="board">The existing workers and pause coordinator.</param>
    /// <param name="token">Stops the task.</param>
    /// <returns>The completed eligibility check.</returns>
    private async Task WaitForLeaderAvailabilityAsync(SubTaskBoard board, CancellationToken token)
    {
        while (true)
        {
            // A hold must be honored before switching ownership or starting another turn.
            await board.WaitForWorkAsync(Task.CompletedTask, null, token).ConfigureAwait(false);
            var now = timeProvider.GetUtcNow();
            if (CanStartLeader(state.Leader, now))
            {
                return;
            }

            var reason = new PhaseChange(
                RunPhase.Queued,
                RunFailure.None,
                $"{state.Leader.Name}: waiting for an availability window with at least one minute remaining. {state.Leader.Availability?.Describe(now)}");
            if (FindNext(RunFailure.None) is { } index && await SwitchAsync(index, reason, token).ConfigureAwait(false))
            {
                continue;
            }

            log.SetPhase(0, reason);
            await board.WaitForWorkAsync(Task.Delay(AvailabilityRetryDelay, timeProvider, token), null, token).ConfigureAwait(false);
        }
    }
}
