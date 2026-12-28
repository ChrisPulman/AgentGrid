// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace AgentGrid.Node;

/// <summary>Writes AOT-compatible JSON-RPC messages and validates message envelopes.</summary>
internal static partial class McpProtocol
{
    /// <summary>Checks the JSON-RPC request shape and duplicate fields.</summary>
    /// <param name="value">Parsed message.</param>
    /// <returns>Whether the message is a request or notification.</returns>
    private static bool Envelope(JsonElement value)
    {
        if (!Text(value, "jsonrpc", out var version) || version != RpcVersion || !Text(value, "method", out _) || !Unique(value))
        {
            return false;
        }

        return !value.TryGetProperty("id", out var id) || id.ValueKind is JsonValueKind.String or JsonValueKind.Number;
    }

    /// <summary>Reads a string field without throwing on malformed inputs.</summary>
    /// <param name="value">Container.</param>
    /// <param name="name">Field name.</param>
    /// <param name="text">Decoded string.</param>
    /// <returns>Whether the field is a string.</returns>
    private static bool Text(JsonElement value, string name, out string text)
    {
        text = string.Empty;
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out var item) || item.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        text = item.GetString()!;
        return true;
    }

    /// <summary>Rejects duplicate object members throughout an input.</summary>
    /// <param name="value">Current JSON element.</param>
    /// <returns>Whether every member is unique.</returns>
    private static bool Unique(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (!Unique(item))
                {
                    return false;
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name) || !Unique(property.Value))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Writes a standard result envelope.</summary>
    /// <param name="id">Request identity.</param>
    /// <param name="write">Result value writer.</param>
    /// <returns>One line of JSON.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Result(JsonElement id, Action<Utf8JsonWriter> write) => Message(id, writer =>
    {
        writer.WritePropertyName("result");
        write(writer);
    });

    /// <summary>Writes a standard protocol error.</summary>
    /// <param name="id">Request identity, or undefined for invalid requests.</param>
    /// <param name="code">JSON-RPC error code.</param>
    /// <param name="message">Sanitized guidance.</param>
    /// <returns>One line of JSON.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Error(JsonElement id, int code, string message) => Message(id, writer =>
    {
        writer.WriteStartObject("error");
        writer.WriteNumber("code", code);
        writer.WriteString("message", message);
        writer.WriteEndObject();
    });

    /// <summary>Writes the request ID preserving its JSON type.</summary>
    /// <param name="id">Request identity.</param>
    /// <param name="write">Response body writer.</param>
    /// <returns>One line of JSON.</returns>
    private static string Message(JsonElement id, Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", RpcVersion);
            writer.WritePropertyName("id");
            if (id.ValueKind == JsonValueKind.Undefined)
            {
                writer.WriteNullValue();
            }
            else
            {
                id.WriteTo(writer);
            }

            write(writer);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, checked((int)buffer.Length));
    }

    /// <summary>Writes a text tool result without interpolating JSON.</summary>
    /// <param name="id">Request identity.</param>
    /// <param name="text">Tool result text.</param>
    /// <param name="failed">Whether the tool failed.</param>
    /// <returns>The response.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string ToolResult(JsonElement id, string text, bool failed) => Result(id, writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartArray("content");
        writer.WriteStartObject();
        writer.WriteString("type", "text");
        writer.WriteString("text", text);
        writer.WriteEndObject();
        writer.WriteEndArray();
        writer.WriteBoolean("isError", failed);
        writer.WriteEndObject();
    });

    /// <summary>Writes the negotiated server capabilities.</summary>
    /// <param name="writer">JSON destination.</param>
    /// <param name="version">Agreed protocol version.</param>
    private static void WriteInitialization(Utf8JsonWriter writer, string version)
    {
        writer.WriteStartObject();
        writer.WriteString("protocolVersion", version);
        writer.WriteStartObject("capabilities");
        writer.WriteStartObject("tools");
        writer.WriteBoolean("listChanged", false);
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteStartObject("serverInfo");
        writer.WriteString("name", "AgentGrid");
        writer.WriteString("version", "1.0.0");
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}
