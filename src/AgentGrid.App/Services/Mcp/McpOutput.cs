// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Text;
using System.Text.Json;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Mcp;

/// <summary>Writes allowlisted MCP results without serializing private domain objects.</summary>
internal static class McpOutput
{
    /// <summary>Task identity field.</summary>
    private const string TaskKey = "taskId";

    /// <summary>Returns allowed actions.</summary>
    /// <param name="grant">Current scope.</param>
    /// <returns>JSON array.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static string Tools(McpGrant grant) => Write(writer =>
    {
        writer.WriteStartArray();
        foreach (var tool in grant.Tools)
        {
            writer.WriteStringValue(tool);
        }

        writer.WriteEndArray();
    });

    /// <summary>Reports a project without paths or repository credentials.</summary>
    /// <param name="grant">Current project.</param>
    /// <returns>Project list.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static string Project(McpGrant grant) => Write(writer =>
    {
        writer.WriteStartArray();
        writer.WriteStartObject();
        writer.WriteString("projectId", grant.Project.Id);
        writer.WriteString("name", grant.Project.Name);
        if (grant.Shared != Guid.Empty)
        {
            writer.WriteString("sharedTaskId", grant.Shared);
        }

        writer.WriteEndObject();
        writer.WriteEndArray();
    });

    /// <summary>Confirms one mutation.</summary>
    /// <param name="id">Task.</param>
    /// <returns>Public reference.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static string Receipt(Guid id) => Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteString(TaskKey, id);
        writer.WriteBoolean("accepted", true);
        writer.WriteEndObject();
    });

    /// <summary>Returns public events for one task and its latest phase.</summary>
    /// <param name="grant">Client.</param>
    /// <param name="thread">Exact turn.</param>
    /// <param name="after">Last cursor seen.</param>
    /// <returns>Public events.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static string Snapshot(McpGrant grant, ThreadViewModel thread, int after) => Write(writer =>
    {
        const int limit = 16_384;
        var answer = thread.Main.Phase.IsFinished ? thread.Main.GetAnswer() : string.Empty;
        writer.WriteStartObject();
        writer.WriteString(TaskKey, thread.TaskId);
        writer.WriteString("phase", thread.Main.Phase.ToString());
        writer.WriteString("answer", answer.AsSpan(0, Math.Min(limit, answer.Length)));
        writer.WriteBoolean("truncated", answer.Length > limit || (grant.Events.TryPeek(out var first) && after < first.Cursor - 1));
        writer.WriteNumber("cursor", grant.Cursor);
        writer.WriteStartArray("events");
        foreach (var item in grant.Events)
        {
            if (item.TaskId != thread.TaskId || item.Cursor <= after)
            {
                continue;
            }

            writer.WriteStartObject();
            writer.WriteNumber("cursor", item.Cursor);
            writer.WriteString("kind", item.Kind);
            writer.WriteString("detail", item.Detail);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    /// <summary>Encodes a bounded public projection.</summary>
    /// <param name="write">Projection.</param>
    /// <returns>Compact JSON.</returns>
    private static string Write(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using var writer = new Utf8JsonWriter(buffer);
        write(writer);
        writer.Flush();
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
