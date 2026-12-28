// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Receives what an agent reports during a run.</summary>
internal interface IRunSink
{
    /// <summary>Gets or sets the current attempt's live native controls.</summary>
    NativeChildControls? Controls { get; set; }

    /// <summary>Gets tool denials verified locally at admission, never from a peer request.</summary>
    IReadOnlyList<string> DeniedTools => [];

    /// <summary>Reports that the agent accepted the task.</summary>
    void Started();

    /// <summary>Reports streamed text.</summary>
    /// <param name="channel">The kind of text.</param>
    /// <param name="utf8">The text, which is valid only during the call.</param>
    void Text(OutputChannel channel, ReadOnlySpan<byte> utf8);

    /// <summary>Reports a tool being used.</summary>
    /// <param name="activity">The activity.</param>
    void Activity(RunActivity activity);

    /// <summary>Reports that the agent is at work without something to show.</summary>
    void Working();

    /// <summary>Reports the conversation identifier.</summary>
    /// <param name="sessionId">The identifier.</param>
    void Session(string sessionId);

    /// <summary>Reports token usage.</summary>
    /// <param name="usage">The usage so far.</param>
    void Usage(RunUsage usage);

    /// <summary>Reports whether an MCP server of the agent works.</summary>
    /// <param name="name">The name of the server.</param>
    /// <param name="isAvailable">Whether the agent can use it.</param>
    void Server(string name, bool isAvailable);

    /// <summary>Asks a person whether the agent may do something.</summary>
    /// <param name="activity">What the agent wants to do.</param>
    /// <param name="cancellationToken">Withdraws the question.</param>
    /// <returns>Whether it is allowed.</returns>
    Task<bool> ApproveAsync(RunActivity activity, CancellationToken cancellationToken);

    /// <summary>Asks a person something that the agent wants to know.</summary>
    /// <param name="question">The questions.</param>
    /// <param name="cancellationToken">Withdraws them.</param>
    /// <returns>The answers.</returns>
    Task<RunAnswer> AskAsync(RunQuestion question, CancellationToken cancellationToken);
}
