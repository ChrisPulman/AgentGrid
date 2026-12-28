// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;

namespace AgentGrid.Node;

/// <summary>Uses the pinned TLS protocol and host scheduler for task automation.</summary>
internal static class TaskAutomation
{
    /// <summary>Submits or observes a task.</summary>
    /// <param name="endpoint">The paired host.</param>
    /// <param name="options">The operation.</param>
    /// <param name="prompt">The submission prompt.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    /// <returns>The command exit code.</returns>
    /// <exception cref="IOException">The host is outdated or disconnected.</exception>
    internal static async Task<int> RunAsync(NodeEndpoint endpoint, TaskOptions options, string prompt, TextWriter output, CancellationToken cancellationToken)
    {
        await using var link = await NodeConnector.ConnectAsync(endpoint, Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        if (link.Acceptance.Protocol < ProtocolLimits.Version)
        {
            throw new IOException("Update the host before submitting tasks.");
        }

        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sending = link.Sender.RunAsync(stopping.Token);
        var beating = BeatAsync(link.Sender, stopping.Token);
        try
        {
            var observer = new TaskObservation(options.Id, options.Action == "events" ? output : null);
            await ReadListAsync(link.Reader, observer, stopping.Token).ConfigureAwait(false);
            if (!observer.Found && options.Action != TaskOptions.Submit)
            {
                await TaskOutput.WriteAsync(output, new(options.Id, "unknown", string.Empty), cancellationToken).ConfigureAwait(false);
                return TaskExit.Unknown;
            }

            Send(link.Sender, options, prompt, link.Acceptance.Node.Id);
            return await ObserveAsync(link.Reader, observer, options.Action, output, stopping.Token).ConfigureAwait(false);
        }
        finally
        {
            await stopping.CancelAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(sending, beating).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
            }
        }
    }

    /// <summary>Reads the initial host run list.</summary>
    /// <param name="reader">The frame source.</param>
    /// <param name="observer">The snapshot builder.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The read operation.</returns>
    /// <exception cref="IOException">The host closed before its list arrived.</exception>
    private static async Task ReadListAsync(FrameReader reader, TaskObservation observer, CancellationToken cancellationToken)
    {
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (reader.Kind != MessageKind.Runs)
            {
                continue;
            }

            observer.OnRuns(WireCodec.ReadRuns(reader.Payload));
            return;
        }

        throw new IOException("Host closed before listing tasks.");
    }

    /// <summary>Queues the command followed by an ordered confirmation barrier.</summary>
    /// <param name="sender">The frame destination.</param>
    /// <param name="options">The operation.</param>
    /// <param name="prompt">The submission prompt.</param>
    /// <param name="hostId">The authenticated host selected to lead the task.</param>
    private static void Send(FrameSender sender, TaskOptions options, string prompt, Guid hostId)
    {
        if (options.Action == TaskOptions.Submit && (options.SharedMemory || options.Thread))
        {
            var leader = new NodeProfile(hostId, options.Installation, "Task CLI", options.Model, string.Empty, options.Permission, options.Directory, string.Empty);
            var task = new TaskRequest(options.Id, prompt, [leader], [], string.Empty, string.Empty) { SharedMemory = options.SharedMemory, AllowCloudMemory = options.AllowCloudMemory };
            var body = JsonSerializer.SerializeToUtf8Bytes(task, ControlJsonContext.Default.TaskRequest);
            sender.Send(MessageKind.StartTask, body, static (buffer, bytes) => buffer.WriteRaw(bytes));
        }
        else if (options.Action == TaskOptions.Submit)
        {
            RunRequest request = new(
                options.Id,
                options.Installation,
                "Task CLI",
                options.Model,
                string.Empty,
                options.Permission,
                options.Directory,
                string.Empty,
                prompt,
                string.Empty,
                Guid.Empty,
                0);
            sender.Send(MessageKind.StartRun, request, WireCodec.WriteRequest);
        }
        else
        {
            if (options.Action == "cancel")
            {
                sender.Send(MessageKind.CancelRun, options.Id, static (buffer, id) => buffer.WriteGuid(id));
            }

            sender.Send(MessageKind.AttachRun, options.Id, static (buffer, id) =>
            {
                buffer.WriteGuid(id);
                buffer.WriteVarint(0);
            });
        }

        sender.Send(MessageKind.Confirm, 1U, static (buffer, id) => buffer.WriteVarint(id));
    }

    /// <summary>Replays retained events before returning a snapshot.</summary>
    /// <param name="reader">The frame source.</param>
    /// <param name="observer">The snapshot builder.</param>
    /// <param name="action">The operation.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="cancellationToken">Stops observation.</param>
    /// <returns>The task exit code.</returns>
    /// <exception cref="IOException">The host disconnected.</exception>
    private static async Task<int> ObserveAsync(FrameReader reader, TaskObservation observer, string action, TextWriter output, CancellationToken cancellationToken)
    {
        var confirmed = false;
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (reader.Kind == MessageKind.Confirmed)
            {
                confirmed = new WireReader(reader.Payload).ReadVarint() == 1;
            }
            else
            {
                RunEventReader.Dispatch(reader.Kind, reader.Payload, observer);
            }

            if (!confirmed || (action == "events" && !observer.IsFinished && observer.ExitCode != TaskExit.Question))
            {
                continue;
            }

            await TaskOutput.WriteAsync(output, observer.Snapshot(), cancellationToken).ConfigureAwait(false);
            return observer.ExitCode;
        }

        throw new IOException("Host closed before confirmation.");
    }

    /// <summary>Keeps an event subscription alive while no events arrive.</summary>
    /// <param name="sender">The frame destination.</param>
    /// <param name="cancellationToken">Stops the heartbeat.</param>
    /// <returns>The heartbeat loop.</returns>
    private static async Task BeatAsync(FrameSender sender, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(ProtocolLimits.Heartbeat);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                sender.Send(MessageKind.Ping);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }
}
