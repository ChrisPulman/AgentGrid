// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Asks single agents short questions. They can only read, and nothing of it appears in the list of tasks.</summary>
internal sealed class QuickRuns
{
    /// <summary>How long an agent may take.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromMinutes(2);

    /// <summary>The questions that wait for an answer.</summary>
    private readonly Dictionary<Guid, QuickRun> _runs = [];

    /// <summary>Asks an agent.</summary>
    /// <param name="link">Its host.</param>
    /// <param name="node">The agent.</param>
    /// <param name="prompt">The question.</param>
    /// <param name="masterHostId">The host at which the user sits.</param>
    /// <param name="token">Cancels this isolated question.</param>
    /// <returns>The answer, or an empty string.</returns>
    internal async Task<string> AskAsync(NodeLink link, NodeProfile node, string prompt, Guid masterHostId, CancellationToken token = default)
    {
        var id = Guid.NewGuid();
        var run = new QuickRun();
        _runs.Add(id, run);
        try
        {
            var request = new RunRequest(id, node.InstallationId, node.Name, node.Model, node.Effort, node.Permission, node.WorkingDirectory, string.Empty, prompt, string.Empty, Guid.Empty, 0);
            token.ThrowIfCancellationRequested();
            return link.StartRun(request with { MasterHostId = masterHostId }) ? await run.Answer.WaitAsync(_patience, token) : string.Empty;
        }
        catch (OperationCanceledException)
        {
            link.CancelRun(id);
            throw;
        }
        catch (TimeoutException)
        {
            link.CancelRun(id);
            return string.Empty;
        }
        finally
        {
            _ = _runs.Remove(id);
        }
    }

    /// <summary>Applies an event when it belongs to one of the questions.</summary>
    /// <param name="item">The event.</param>
    /// <param name="link">The host.</param>
    internal void Apply(in FeedEvent item, NodeLink? link)
    {
        if (_runs.TryGetValue(item.Lane.RunId, out var run) && run.Apply(item))
        {
            link?.ResolveApproval(item.Lane.RunId, item.Number, RunAnswer.Declined);
        }
    }
}
