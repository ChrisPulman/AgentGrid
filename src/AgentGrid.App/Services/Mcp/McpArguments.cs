// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.App.Services.Mcp;

/// <summary>Validates the entire payload again at the privileged boundary.</summary>
/// <param name="Target">Project or task identifier.</param>
/// <param name="Request">Idempotency key.</param>
/// <param name="Prompt">User prompt.</param>
/// <param name="After">Event cursor.</param>
internal sealed record McpArguments(Guid Target, Guid Request, string Prompt, int After)
{
    /// <summary>Task identifier field.</summary>
    private const string TaskKey = "taskId";

    /// <summary>Reads only exact supported field sets.</summary>
    /// <param name="tool">Approved operation.</param>
    /// <param name="json">Argument object.</param>
    /// <returns>The validated fields.</returns>
    /// <exception cref="InvalidOperationException">Invalid arguments.</exception>
    internal static McpArguments Read(string tool, string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (!fields.TryAdd(property.Name, property.Value))
            {
                throw new InvalidOperationException("Duplicate argument.");
            }
        }

        return tool switch
        {
            McpAccess.Launch => Mutation(fields, "projectId"),
            McpAccess.Message => Mutation(fields, TaskKey),
            McpAccess.Events => Monitor(fields),
            _ when fields.Count == 0 => new(default, default, string.Empty, 0),
            _ => throw new InvalidOperationException("Unexpected arguments."),
        };
    }

    /// <summary>Parses one task or project identifier.</summary>
    /// <param name="fields">Inputs.</param>
    /// <param name="key">Expected key.</param>
    /// <returns>Nonempty identifier.</returns>
    /// <exception cref="InvalidOperationException">Missing identifier.</exception>
    private static Guid Identifier(Dictionary<string, JsonElement> fields, string key) =>
        fields.TryGetValue(key, out var field) && field.TryGetGuid(out var id) && id != Guid.Empty ? id : throw new InvalidOperationException("Missing ID.");

    /// <summary>Reads a scoped cursor.</summary>
    /// <param name="fields">Inputs.</param>
    /// <returns>The subscription.</returns>
    /// <exception cref="InvalidOperationException">Invalid cursor.</exception>
    private static McpArguments Monitor(Dictionary<string, JsonElement> fields)
    {
        var target = Identifier(fields, TaskKey);
        _ = fields.Remove(TaskKey);
        var after = 0;
        if (fields.Remove("after", out var cursor) && (!cursor.TryGetInt32(out after) || after < 0))
        {
            throw new InvalidOperationException("Invalid cursor.");
        }

        return fields.Count == 0 ? new(target, default, string.Empty, after) : throw new InvalidOperationException("Unexpected field.");
    }

    /// <summary>Reads an idempotent operation.</summary>
    /// <param name="fields">Inputs.</param>
    /// <param name="key">Scope field.</param>
    /// <returns>The mutation.</returns>
    /// <exception cref="InvalidOperationException">Invalid operation.</exception>
    private static McpArguments Mutation(Dictionary<string, JsonElement> fields, string key)
    {
        const int count = 3;
        const int maximum = 8000;
        if (fields.Count != count || !fields.TryGetValue("prompt", out var field) || string.IsNullOrWhiteSpace(field.GetString()) || field.GetString()!.Length > maximum)
        {
            throw new InvalidOperationException("Invalid prompt.");
        }

        return new(Identifier(fields, key), Identifier(fields, "requestId"), field.GetString()!, 0);
    }
}
