// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;

namespace AgentGrid.Node;

/// <summary>Answers inspected questions using separately supplied approval credentials.</summary>
internal static class TaskApproval
{
    /// <summary>The confirmation after an approval answer.</summary>
    private const uint AnswerBoundary = 2;

    /// <summary>Runs the explicitly enabled approval interface.</summary>
    /// <param name="args">The response options.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="token">The operation deadline.</param>
    /// <returns>The process result.</returns>
    /// <exception cref="ArgumentException">The dedicated configuration is absent or invalid.</exception>
    internal static async Task<int> RunAsync(string[] args, TextWriter output, CancellationToken token)
    {
        var options = TaskApprovalOptions.Parse(args);
        var path = RequireConfig(Environment.GetEnvironmentVariable("AGENTGRID_APPROVAL_CONFIG"), Environment.GetEnvironmentVariable("AGENTGRID_TASK_CONFIG"));
        var endpoint = await TaskCommand.ReadEndpointAsync(path).ConfigureAwait(false);
        return await RunAsync(endpoint, options, output, token).ConfigureAwait(false);
    }

    /// <summary>Checks current state and submits one response on the same authenticated connection.</summary>
    /// <param name="endpoint">The separately authorized endpoint.</param>
    /// <param name="options">The inspected question and response.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="token">The operation deadline.</param>
    /// <returns>The process result.</returns>
    /// <exception cref="IOException">The response cannot be confirmed.</exception>
    internal static async Task<int> RunAsync(NodeEndpoint endpoint, TaskApprovalOptions options, TextWriter output, CancellationToken token)
    {
        await using var link = await NodeConnector.ConnectAsync(endpoint, Guid.NewGuid(), token).ConfigureAwait(false);
        if (link.Acceptance.Protocol < ProtocolLimits.Version)
        {
            throw new IOException("Update the host before answering task approvals.");
        }

        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(token);
        var sending = link.Sender.RunAsync(stopping.Token);
        try
        {
            var observer = new TaskObservation(options.Id, null);
            Attach(link.Sender, options.Id);
            await ReadThroughAsync(link.Reader, observer, 1, token).ConfigureAwait(false);
            if (!IsCurrent(observer, options))
            {
                await TaskOutput.WriteAsync(output, new(options.Id, "stale", "Inspect the current pending question before answering."), token).ConfigureAwait(false);
                return Program.Failure;
            }

            Answer(link.Sender, options);
            await ReadThroughAsync(link.Reader, observer, AnswerBoundary, token).ConfigureAwait(false);
            var unresolved = observer.Questions.ContainsKey(options.Question);
            var response = new TaskReply(options.Id, unresolved ? "refused" : "resolved", unresolved ? "The host did not resolve this question." : string.Empty);
            await TaskOutput.WriteAsync(output, response, token).ConfigureAwait(false);
            return unresolved ? Program.Failure : 0;
        }
        finally
        {
            await stopping.CancelAsync().ConfigureAwait(false);
            try
            {
                await sending.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
            }
        }
    }

    /// <summary>Requires an explicit file separate from ordinary automation.</summary>
    /// <param name="path">The dedicated path.</param>
    /// <param name="ordinary">The ordinary task configuration.</param>
    /// <returns>The absolute approval path.</returns>
    /// <exception cref="ArgumentException">Approval access has not been explicitly enabled.</exception>
    internal static string RequireConfig(string? path, string? ordinary)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!Path.IsPathFullyQualified(path) || (!string.IsNullOrWhiteSpace(ordinary) && string.Equals(Path.GetFullPath(path), Path.GetFullPath(ordinary), comparison)))
        {
            throw new ArgumentException("Set AGENTGRID_APPROVAL_CONFIG to a dedicated absolute credential file.");
        }

        return Path.GetFullPath(path);
    }

    /// <summary>Checks that the exact inspected question still awaits an explicit response.</summary>
    /// <param name="observer">Current retained state.</param>
    /// <param name="options">The response.</param>
    /// <returns>Whether the response is still applicable.</returns>
    internal static bool IsCurrent(TaskObservation observer, TaskApprovalOptions options) =>
        observer.Found && !observer.IsFinished && observer.Snapshot().Sequence == options.Sequence
        && observer.Questions.Count == 1 && observer.Questions.TryGetValue(options.Question, out var pending)
        && (options.Allowed ? pending.Question.Questions.Length == (options.Text.Length > 0 ? 1 : 0) : options.Text.Length == 0);

    /// <summary>Requests retained events and an ordered boundary.</summary>
    /// <param name="sender">The outgoing frames.</param>
    /// <param name="id">The task.</param>
    private static void Attach(FrameSender sender, Guid id)
    {
        sender.Send(MessageKind.AttachRun, id, static (buffer, value) =>
        {
            buffer.WriteGuid(value);
            buffer.WriteVarint(0);
        });
        sender.Send(MessageKind.Confirm, 1U, static (buffer, value) => buffer.WriteVarint(value));
    }

    /// <summary>Sends the explicit response followed by its ordered boundary.</summary>
    /// <param name="sender">The outgoing frames.</param>
    /// <param name="options">The response.</param>
    private static void Answer(FrameSender sender, TaskApprovalOptions options)
    {
        sender.Send(MessageKind.ResolveApproval, options, static (buffer, value) =>
        {
            buffer.WriteGuid(value.Id);
            buffer.WriteCount(value.Question);
            buffer.WriteBoolean(value.Allowed);
            WireCodec.WriteStrings(buffer, value.Text.Length == 0 ? [] : [value.Text]);
        });
        sender.Send(MessageKind.Confirm, AnswerBoundary, static (buffer, value) => buffer.WriteVarint(value));
    }

    /// <summary>Reads events through the requested ordered boundary.</summary>
    /// <param name="reader">The incoming frames.</param>
    /// <param name="observer">Current task state.</param>
    /// <param name="boundary">The expected confirmation.</param>
    /// <param name="token">The deadline.</param>
    /// <returns>The read operation.</returns>
    /// <exception cref="IOException">The host disconnected.</exception>
    private static async Task ReadThroughAsync(FrameReader reader, TaskObservation observer, uint boundary, CancellationToken token)
    {
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            if (reader.Kind == MessageKind.Confirmed && new WireReader(reader.Payload).ReadVarint() == boundary)
            {
                return;
            }

            if (reader.Kind == MessageKind.Runs)
            {
                observer.OnRuns(WireCodec.ReadRuns(reader.Payload));
            }
            else
            {
                RunEventReader.Dispatch(reader.Kind, reader.Payload, observer);
            }
        }

        throw new IOException("The host disconnected before confirming the approval response.");
    }
}
