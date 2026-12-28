// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;

namespace AgentGrid.Node;

/// <summary>Reads and validates a completed task result without starting or approving work.</summary>
internal static class TaskResult
{
    /// <summary>Invalid or incomplete structured result.</summary>
    internal const int Invalid = 7;

    /// <summary>The maximum schema size.</summary>
    private const int SchemaBytes = 65_536;

    /// <summary>Validates the schema before connecting, then replays the selected task.</summary>
    /// <param name="endpoint">The paired host.</param>
    /// <param name="id">The existing task.</param>
    /// <param name="schemaPath">The local schema file.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="cancellationToken">Stops observation.</param>
    /// <returns>The process result.</returns>
    /// <exception cref="IOException">The file or host cannot be read.</exception>
    /// <exception cref="ArgumentException">The schema is unsupported.</exception>
    internal static async Task<int> RunAsync(NodeEndpoint endpoint, Guid id, string schemaPath, TextWriter output, CancellationToken cancellationToken)
    {
        using var schema = await ReadSchemaAsync(schemaPath, cancellationToken).ConfigureAwait(false);
        TaskResultSchema.Require(schema.RootElement);
        await using var link = await NodeConnector.ConnectAsync(endpoint, Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sending = link.Sender.RunAsync(stopping.Token);
        try
        {
            var observer = new TaskResultObserver(id);
            await ReadListAsync(link.Reader, observer, stopping.Token).ConfigureAwait(false);
            if (!observer.Found)
            {
                return await ErrorAsync(output, id, TaskExit.Unknown, "unknown", cancellationToken).ConfigureAwait(false);
            }

            link.Sender.Send(MessageKind.AttachRun, id, static (buffer, run) =>
            {
                buffer.WriteGuid(run);
                buffer.WriteVarint(0);
            });
            link.Sender.Send(MessageKind.Confirm, 1U, static (buffer, barrier) => buffer.WriteVarint(barrier));
            await ReplayAsync(link.Reader, observer, stopping.Token).ConfigureAwait(false);
            return await WriteAsync(id, observer, schema.RootElement, output, cancellationToken).ConfigureAwait(false);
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

    /// <summary>Checks a retained answer and emits one complete result envelope.</summary>
    /// <param name="id">The task.</param>
    /// <param name="observer">The bounded replay.</param>
    /// <param name="schema">The validated schema.</param>
    /// <param name="output">The JSON destination.</param>
    /// <param name="cancellationToken">Stops output.</param>
    /// <returns>The validation result.</returns>
    internal static async Task<int> WriteAsync(Guid id, TaskResultObserver observer, JsonElement schema, TextWriter output, CancellationToken cancellationToken)
    {
        if (observer.Phase != RunPhase.Completed)
        {
            var code = observer.Phase == RunPhase.AwaitingApproval ? TaskExit.Question : Invalid;
            return await ErrorAsync(output, id, code, "incomplete_result", cancellationToken).ConfigureAwait(false);
        }

        try
        {
            using var answer = JsonDocument.Parse(observer.Answer);
            if (!TaskResultSchema.UniqueObjects(answer.RootElement) || !TaskResultSchema.Matches(schema, answer.RootElement))
            {
                return await ErrorAsync(output, id, Invalid, "invalid_result", cancellationToken).ConfigureAwait(false);
            }

            await using var data = new MemoryStream();
            await using (var writer = new Utf8JsonWriter(data))
            {
                writer.WriteStartObject();
                writer.WriteString("taskId", id);
                writer.WriteString("type", "result");
                writer.WritePropertyName("value");
                answer.RootElement.WriteTo(writer);
                writer.WriteEndObject();
            }

            await output.WriteLineAsync(Encoding.UTF8.GetString(data.GetBuffer(), 0, (int)data.Length).AsMemory(), cancellationToken).ConfigureAwait(false);
            return 0;
        }
        catch (JsonException)
        {
            return await ErrorAsync(output, id, Invalid, "invalid_result", cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Loads only a bounded schema file.</summary>
    /// <param name="path">The local file.</param>
    /// <param name="cancellationToken">Stops file access.</param>
    /// <returns>The parsed schema.</returns>
    /// <exception cref="ArgumentException">The schema exceeds its bound or is not JSON.</exception>
    private static async Task<JsonDocument> ReadSchemaAsync(string path, CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(path);
        var bytes = new byte[SchemaBytes + 1];
        var count = 0;
        while (count < bytes.Length)
        {
            var read = await file.ReadAsync(bytes.AsMemory(count), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            count += read;
        }

        if (count > SchemaBytes)
        {
            throw new ArgumentException("Schema exceeds 64 KiB.");
        }

        try
        {
            return JsonDocument.Parse(bytes.AsMemory(0, count));
        }
        catch (JsonException error)
        {
            throw new ArgumentException("Schema is not valid JSON.", error);
        }
    }

    /// <summary>Waits for the authoritative run list.</summary>
    /// <param name="reader">The frame source.</param>
    /// <param name="observer">The task observer.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>The read operation.</returns>
    /// <exception cref="IOException">The host disconnected.</exception>
    private static async Task ReadListAsync(FrameReader reader, TaskResultObserver observer, CancellationToken cancellationToken)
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

    /// <summary>Replays retained events through the ordered confirmation.</summary>
    /// <param name="reader">The frame source.</param>
    /// <param name="observer">The task observer.</param>
    /// <param name="cancellationToken">Stops reading.</param>
    /// <returns>The read operation.</returns>
    /// <exception cref="IOException">The host disconnected.</exception>
    private static async Task ReplayAsync(FrameReader reader, TaskResultObserver observer, CancellationToken cancellationToken)
    {
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (reader.Kind == MessageKind.Confirmed && new WireReader(reader.Payload).ReadVarint() == 1)
            {
                return;
            }

            RunEventReader.Dispatch(reader.Kind, reader.Payload, observer);
        }

        throw new IOException("Host closed before confirming the result snapshot.");
    }

    /// <summary>Writes a stable result error.</summary>
    /// <param name="output">The JSON destination.</param>
    /// <param name="id">The task.</param>
    /// <param name="code">The exit code.</param>
    /// <param name="type">The error type.</param>
    /// <param name="cancellationToken">Stops output.</param>
    /// <returns>The supplied exit code.</returns>
    private static async Task<int> ErrorAsync(TextWriter output, Guid id, int code, string type, CancellationToken cancellationToken)
    {
        await TaskOutput.WriteAsync(output, new(id, type, "No validated completed result is available."), cancellationToken).ConfigureAwait(false);
        return code;
    }
}
