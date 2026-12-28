// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests.Fakes;

/// <summary>Keeps what a driver reports.</summary>
/// <param name="isAllowed">The answer to every question.</param>
/// <param name="texts">The answers to what the agent wants to know.</param>
internal sealed class RecordingSink(bool isAllowed, params string[] texts) : IRunSink
{
    /// <summary>Gets the answer of the agent.</summary>
    public StringBuilder Answer { get; } = new();

    /// <summary>Gets the thoughts of the agent.</summary>
    public StringBuilder Reasoning { get; } = new();

    /// <summary>Gets the tools the agent used.</summary>
    public List<RunActivity> Activities { get; } = [];

    /// <summary>Gets the questions of the agent.</summary>
    public List<RunActivity> Questions { get; } = [];

    /// <summary>Gets what the agent wanted to know.</summary>
    public List<AgentQuestion> Wanted { get; } = [];

    /// <summary>Gets how often the agent showed that it is at work without saying what it does.</summary>
    public int Signs { get; private set; }

    /// <summary>Gets the conversation.</summary>
    public string SessionId { get; private set; } = string.Empty;

    /// <summary>Gets the used tokens.</summary>
    public RunUsage Used { get; private set; }

    /// <summary>Gets a value indicating whether the agent has begun.</summary>
    public bool HasStarted { get; private set; }

    /// <inheritdoc/>
    public NativeChildControls? Controls { get; set; }

    /// <inheritdoc/>
    public void Started() => HasStarted = true;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Text(OutputChannel channel, ReadOnlySpan<byte> utf8) => (channel == OutputChannel.Answer ? Answer : Reasoning).Append(Encoding.UTF8.GetString(utf8));

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Activity(RunActivity activity) => Activities.Add(activity);

    /// <inheritdoc/>
    public void Working() => Signs++;

    /// <inheritdoc/>
    public void Session(string sessionId) => SessionId = sessionId;

    /// <inheritdoc/>
    public void Usage(RunUsage usage) => Used = usage;

    /// <inheritdoc/>
    public void Server(string name, bool isAvailable)
    {
        // The protocols under test do not report servers.
    }

    /// <inheritdoc/>
    public Task<bool> ApproveAsync(RunActivity activity, CancellationToken cancellationToken)
    {
        Questions.Add(activity);
        return Task.FromResult(isAllowed);
    }

    /// <inheritdoc/>
    public Task<RunAnswer> AskAsync(RunQuestion question, CancellationToken cancellationToken)
    {
        Questions.Add(question.Activity);
        Wanted.AddRange(question.Questions);
        return Task.FromResult(new RunAnswer(isAllowed, texts));
    }
}
