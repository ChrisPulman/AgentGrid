// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Is one short question to one agent, without an orchestrator and without a place in the list of tasks.</summary>
internal sealed class QuickRun
{
    /// <summary>The answer so far.</summary>
    private readonly StringBuilder _text = new();

    /// <summary>Ends with the agent.</summary>
    private readonly TaskCompletionSource<string> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the answer, or an empty string when the agent has none.</summary>
    public Task<string> Answer => _answer.Task;

    /// <summary>Applies an event.</summary>
    /// <param name="item">The event.</param>
    /// <returns>Whether the agent wants something from the user, which nobody is there to give.</returns>
    internal bool Apply(in FeedEvent item)
    {
        if (item is { Kind: FeedKind.Answer, Text: { } text })
        {
            _ = _text.Append(text);
        }
        else if (item.Value is PhaseChange { Phase.IsFinished: true } end)
        {
            _ = _answer.TrySetResult(end.Phase == RunPhase.Completed ? _text.ToString() : string.Empty);
        }

        return item.Kind == FeedKind.Approval;
    }
}
