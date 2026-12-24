// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Reads the skills and MCP servers an agent has. Only names and descriptions leave this class, never settings.</summary>
internal static class ToolLists
{
    /// <summary>The longest description to publish. Orchestrators read many of them.</summary>
    private const int MaxDescription = 200;

    /// <summary>The largest settings file to read.</summary>
    private const long MaxSettings = 64 * 1024 * 1024;

    /// <summary>Reads a list of skills.</summary>
    /// <param name="list">A cursor on the list.</param>
    /// <returns>The skills that are installed and switched on.</returns>
    internal static SkillInfo[] ReadSkills(JsonCursor list)
    {
        var skills = new List<SkillInfo>();
        while (list.MoveNext(out var item))
        {
            // Commands that belong to the agent itself are no reason to choose a node.
            if (item["builtin"u8].Token == System.Text.Json.JsonTokenType.True || item["enabled"u8].Token == System.Text.Json.JsonTokenType.False)
            {
                continue;
            }

            var description = item["description"u8].GetString();
            skills.Add(new(item["name"u8].GetString(), description.Length > MaxDescription ? $"{description.AsSpan(0, MaxDescription)}…" : description));
        }

        return [.. skills];
    }

    /// <summary>Reads the names of MCP servers.</summary>
    /// <param name="servers">A cursor on the object that has a property for each server.</param>
    /// <returns>The servers that are switched on.</returns>
    internal static string[] ReadServers(JsonCursor servers)
    {
        var names = new List<string>();
        while (servers.MoveNext(out var name, out var server))
        {
            if (server["enabled"u8].Token != System.Text.Json.JsonTokenType.False)
            {
                names.Add(name);
            }
        }

        return [.. names];
    }

    /// <summary>Reads the names of the MCP servers in an agent's settings.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="variable">The variable that moves the settings folder.</param>
    /// <param name="home">The usual settings folder, relative to the user's folder.</param>
    /// <param name="name">The settings file, relative to the settings folder.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The servers.</returns>
    internal static async Task<string[]> ReadServersAsync(AgentSpec agent, string variable, string home, string name, CancellationToken cancellationToken)
    {
        var folder = agent.Environment.TryGetValue(variable, out var own) ? own : Environment.GetEnvironmentVariable(variable);
        folder = string.IsNullOrEmpty(folder) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), home) : folder;
        var file = new FileInfo(Path.Combine(folder, name));
        if (!file.Exists || file.Length is 0 or > MaxSettings)
        {
            return [];
        }

        try
        {
            var content = await File.ReadAllBytesAsync(file.FullName, cancellationToken).ConfigureAwait(false);
            return ReadServers(new JsonCursor(content)["mcpServers"u8]);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // The agent may be writing the file. Its servers are read again with the next refresh.
            return [];
        }
    }
}
