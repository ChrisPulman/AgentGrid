// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Mcp;

/// <summary>A concise audit row with the complete metadata available for inspection.</summary>
/// <param name="Action">Operation and result.</param>
/// <param name="Detail">Client and timestamp.</param>
/// <param name="Record">Original audit line.</param>
internal sealed record McpAuditItem(string Action, string Detail, string Record)
{
    /// <summary>Creates a display row from a retained audit line.</summary>
    /// <param name="line">Original entry.</param>
    /// <returns>Concise row.</returns>
    internal static McpAuditItem From(string line)
    {
        const int columns = 3;
        var fields = line.Split(" · ");
        if (fields.Length < columns)
        {
            return new(line, string.Empty, line);
        }

        var action = fields[columns - 1] switch
        {
            "Allowed projects_list" => "Viewed project",
            "Allowed tasks_events" => "Viewed task events",
            "Allowed tasks_launch" => "Launch confirmed",
            "Allowed tasks_message" => "Message confirmed",
            "Requested tasks_message" => "Requested a message",
            "Requested tasks_launch" => "Requested a new task",
            "Revoked" => "Access revoked",
            var value when value.StartsWith("Granted ", StringComparison.Ordinal) => "Access granted",
            var value => value,
        };
        return new(action, $"{fields[1]} · {fields[0]}", line);
    }

    /// <summary>Translates fixed tool names into permission labels.</summary>
    /// <param name="tool">Approved tool.</param>
    /// <returns>Human-readable permission.</returns>
    internal static string Permission(string tool) => tool switch
    {
        McpAccess.Events => "View events and answers",
        McpAccess.Message => "Send messages",
        McpAccess.Launch => "Launch read-only tasks",
        _ => "View project",
    };
}
