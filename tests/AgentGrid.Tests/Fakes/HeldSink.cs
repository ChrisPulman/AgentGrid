// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests.Fakes;

/// <summary>Holds a question of an agent back like a person who takes a long time.</summary>
internal sealed class HeldSink : IRunSink
{
    /// <summary>Whether the agent has asked.</summary>
    private readonly TaskCompletionSource _question = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The answer.</summary>
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets a task that ends when the agent asks.</summary>
    public Task Question => _question.Task;

    /// <inheritdoc/>
    public NativeChildControls? Controls { get; set; }

    /// <inheritdoc/>
    public void Started()
    {
        // Only the question matters.
    }

    /// <inheritdoc/>
    public void Text(OutputChannel channel, ReadOnlySpan<byte> utf8)
    {
        // Only the question matters.
    }

    /// <inheritdoc/>
    public void Activity(RunActivity activity)
    {
        // Only the question matters.
    }

    /// <inheritdoc/>
    public void Working()
    {
        // Only the question matters.
    }

    /// <inheritdoc/>
    public void Session(string sessionId)
    {
        // Only the question matters.
    }

    /// <inheritdoc/>
    public void Usage(RunUsage usage)
    {
        // Only the question matters.
    }

    /// <inheritdoc/>
    public void Server(string name, bool isAvailable)
    {
        // Only the question matters.
    }

    /// <inheritdoc/>
    public Task<bool> ApproveAsync(RunActivity activity, CancellationToken cancellationToken)
    {
        _question.SetResult();
        return _answer.Task.WaitAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<RunAnswer> AskAsync(RunQuestion question, CancellationToken cancellationToken) =>
        new(await ApproveAsync(question.Activity, cancellationToken).ConfigureAwait(false), []);

    /// <summary>Answers the question.</summary>
    /// <param name="isAllowed">The answer.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Answer(bool isAllowed) => _answer.SetResult(isAllowed);
}
