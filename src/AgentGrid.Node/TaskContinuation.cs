// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;
using ReactiveUI.Primitives;

namespace AgentGrid.Node;

/// <summary>Queues a turn with an acknowledgement that survives client retries.</summary>
internal static class TaskContinuation
{
    /// <summary>Appends one prompt using a caller-provided order identifier.</summary>
    /// <param name="endpoint">Selected host.</param>
    /// <param name="args">Operation, parent and order.</param>
    /// <param name="input">Prompt stream.</param>
    /// <param name="output">Response stream.</param>
    /// <param name="token">Command deadline.</param>
    /// <returns>The process result.</returns>
    /// <exception cref="ArgumentException">Identifiers or prompt are invalid.</exception>
    /// <exception cref="IOException">The host cannot confirm delivery.</exception>
    internal static async Task<int> RunAsync(NodeEndpoint endpoint, string[] args, TextReader input, TextWriter output, CancellationToken token)
    {
        const int guidBytes = 16;
        if (args is not [_, "--id", var parent, "--order", var key]
            || !Guid.TryParse(parent, out var id) || id == Guid.Empty
            || !Guid.TryParse(key, out var order) || order == Guid.Empty || order == id)
        {
            throw new ArgumentException("Use --id <parent UUID> --order <new UUID>.", nameof(args));
        }

        var prompt = await TaskCommand.ReadPromptAsync(input).ConfigureAwait(false);
        await using var link = new NodeLink(endpoint, new TaskObservation(id, null), TimeProvider.System);
        var ready = new TaskCompletionSource<LinkState>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = link.Link.Subscribe(status =>
        {
            if (status.State is LinkState.Online or LinkState.Outdated or LinkState.Refused)
            {
                _ = ready.TrySetResult(status.State);
            }
        });
        link.Start();
        if (await ready.Task.WaitAsync(token).ConfigureAwait(false) != LinkState.Online)
        {
            throw new IOException("Check pairing and the selected host.");
        }

        var queue = args[0] == "queue";
        var reply = await link.CallAsync(
            HostCall.ContinueThread,
            (id, order, queue, prompt),
            static (buffer, state) =>
            {
                buffer.WriteGuid(state.id);
                buffer.WriteGuid(state.order);
                buffer.WriteBoolean(state.queue);
                buffer.WriteString(state.prompt);
            },
            token).ConfigureAwait(false);
        if (reply.Length != guidBytes)
        {
            throw new IOException("Invalid queue confirmation.");
        }

        var child = new Guid(reply);
        var result = child == Guid.Empty ? new TaskReply(id, "queued", order.ToString()) : new TaskReply(child, "started", order.ToString());
        await TaskOutput.WriteAsync(output, result, token).ConfigureAwait(false);
        return 0;
    }
}
