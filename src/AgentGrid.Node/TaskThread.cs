// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;

namespace AgentGrid.Node;

/// <summary>Inspects retained node conversations without changing their state.</summary>
internal static class TaskThread
{
    /// <summary>Maximum summaries returned in a single snapshot.</summary>
    private const int MaximumThreads = 256;

    /// <summary>Lists conversations or replays one through an ordered barrier.</summary>
    /// <param name="endpoint">The paired host.</param>
    /// <param name="args">List or show with an identifier.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <returns>Zero, unknown, or pending human input.</returns>
    /// <exception cref="ArgumentException">The arguments are invalid.</exception>
    /// <exception cref="IOException">The host closed before a snapshot.</exception>
    internal static async Task<int> RunAsync(NodeEndpoint endpoint, string[] args, TextWriter output, CancellationToken cancellationToken)
    {
        var id = Parse(args);
        await using var link = await NodeConnector.ConnectAsync(endpoint, Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        if (link.Acceptance.Protocol < ProtocolLimits.Version)
        {
            throw new IOException("Update the host before inspecting threads.");
        }

        var runs = await ReadListAsync(link.Reader, cancellationToken).ConfigureAwait(false);
        if (id == Guid.Empty)
        {
            var entries = new TaskThreadItem[Math.Min(runs.Length, MaximumThreads)];
            var truncated = runs.Length > MaximumThreads;
            for (var index = 0; index < entries.Length; index++)
            {
                var item = runs[index];
                entries[index] = TaskThreadItem.From(item);
                truncated |= item.Prompt.Length > TaskThreadItem.TextLimit || item.Leader.Length > TaskThreadItem.TextLimit;
            }

            await WriteAsync(output, new("threads", entries) { Truncated = truncated }, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        var run = Array.Find(runs, item => item.RunId == id);
        if (run is null)
        {
            await TaskOutput.WriteAsync(output, new(id, "unknown", "The paired host does not retain this thread."), cancellationToken).ConfigureAwait(false);
            return TaskExit.Unknown;
        }

        return await ShowAsync(link, run, output, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Validates command syntax before opening the connection.</summary>
    /// <param name="args">The command words.</param>
    /// <returns>The selected identifier, or empty for list.</returns>
    /// <exception cref="ArgumentException">The command is invalid.</exception>
    internal static Guid Parse(string[] args)
    {
        if (args is ["list"])
        {
            return Guid.Empty;
        }

        if (args is ["show", "--id", var value] && Guid.TryParse(value, out var id) && id != Guid.Empty)
        {
            return id;
        }

        throw new ArgumentException("Use task thread list or task thread show --id <uuid>.");
    }

    /// <summary>Reads the retained list sent after authentication.</summary>
    /// <param name="reader">The frame reader.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>The retained host runs.</returns>
    /// <exception cref="IOException">The host disconnected.</exception>
    private static async Task<RunSummary[]> ReadListAsync(FrameReader reader, CancellationToken cancellationToken)
    {
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (reader.Kind == MessageKind.Runs)
            {
                return WireCodec.ReadRuns(reader.Payload);
            }
        }

        throw new IOException("Host closed before listing threads.");
    }

    /// <summary>Attaches and collects all retained events preceding confirmation.</summary>
    /// <param name="link">The connection.</param>
    /// <param name="run">The selected summary.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="cancellationToken">Stops observation.</param>
    /// <returns>The snapshot exit code.</returns>
    /// <exception cref="IOException">The host disconnected.</exception>
    private static async Task<int> ShowAsync(OpenLink link, RunSummary run, TextWriter output, CancellationToken cancellationToken)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sending = link.Sender.RunAsync(stopping.Token);
        try
        {
            var observer = new TaskThreadObserver(run);
            link.Sender.Send(MessageKind.AttachRun, run.RunId, static (buffer, id) =>
            {
                buffer.WriteGuid(id);
                buffer.WriteVarint(0);
            });
            link.Sender.Send(MessageKind.Confirm, 1U, static (buffer, id) => buffer.WriteVarint(id));
            while (await link.Reader.ReadAsync(stopping.Token).ConfigureAwait(false))
            {
                if (link.Reader.Kind == MessageKind.Confirmed && new WireReader(link.Reader.Payload).ReadVarint() == 1)
                {
                    await WriteAsync(output, observer.Snapshot(), cancellationToken).ConfigureAwait(false);
                    return observer.NeedsHuman ? TaskExit.Question : 0;
                }

                RunEventReader.Dispatch(link.Reader.Kind, link.Reader.Payload, observer);
            }

            throw new IOException("Host closed before confirming the thread snapshot.");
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

    /// <summary>Writes one complete response.</summary>
    /// <param name="output">The destination.</param>
    /// <param name="reply">The bounded snapshot.</param>
    /// <param name="cancellationToken">Stops output.</param>
    /// <returns>The write.</returns>
    private static async Task WriteAsync(TextWriter output, TaskThreadReply reply, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(reply, TaskThreadJson.Default.TaskThreadReply);
        await output.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
    }
}
