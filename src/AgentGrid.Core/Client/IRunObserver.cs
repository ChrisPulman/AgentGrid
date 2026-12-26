// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Core.Client;

/// <summary>Receives the events of runs and tasks on the link's read thread. Spans are valid only during the call.</summary>
internal interface IRunObserver
{
    /// <summary>Handles the list of runs and tasks the host remembers. It arrives first on each new connection.</summary>
    /// <param name="runs">The runs and tasks.</param>
    void OnRuns(RunSummary[] runs);

    /// <summary>Decides whether an event is new. A replay can repeat events that were already handled.</summary>
    /// <param name="runId">The run.</param>
    /// <param name="sequence">The event's number, which rises by one with each event of the run.</param>
    /// <returns>Whether to deliver the event.</returns>
    bool Accept(Guid runId, uint sequence);

    /// <summary>Handles a sub-task that was given to a node.</summary>
    /// <param name="lane">The new lane.</param>
    /// <param name="info">The sub-task.</param>
    void OnLane(LaneKey lane, LaneInfo info);

    /// <summary>Handles a change of phase.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="change">The new phase.</param>
    void OnPhase(LaneKey lane, PhaseChange change);

    /// <summary>Handles streamed text.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="channel">The kind of text.</param>
    /// <param name="utf8">The text.</param>
    void OnText(LaneKey lane, OutputChannel channel, ReadOnlySpan<byte> utf8);

    /// <summary>Handles a tool being used.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="activity">The activity.</param>
    void OnActivity(LaneKey lane, RunActivity activity);

    /// <summary>Handles a question of an agent.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="approvalId">The number of the question.</param>
    /// <param name="question">What the agent wants.</param>
    void OnApproval(LaneKey lane, int approvalId, RunQuestion question);

    /// <summary>Handles an answered approval.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="approvalId">The approval.</param>
    /// <param name="answer">The answer.</param>
    void OnApprovalResolved(LaneKey lane, int approvalId, RunAnswer answer);

    /// <summary>Handles the conversation identifier.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="sessionId">The identifier.</param>
    void OnSession(LaneKey lane, string sessionId);

    /// <summary>Handles token usage.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="usage">The usage so far.</param>
    void OnUsage(LaneKey lane, RunUsage usage);

    /// <summary>Handles a regular sign of life.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="progress">The progress.</param>
    void OnProgress(LaneKey lane, RunProgress progress);
}
