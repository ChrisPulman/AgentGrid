// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Reads the skills and MCP servers an agent has. Only names and descriptions leave this class, never settings.</summary>
internal static class ToolLists
{
    /// <summary>The longest description to publish. Orchestrators read many of them.</summary>
    private const int MaxDescription = 200;

    /// <summary>What Pi writes in front of the name of a skill.</summary>
    private const string SkillKind = "skill:";

    /// <summary>The largest settings file to read.</summary>
    private const long MaxSettings = 64 * 1024 * 1024;

    /// <summary>Gets the characters between the values of a JSON text.</summary>
    private static ReadOnlySpan<byte> Blanks => " \t\r\n"u8;

    /// <summary>Gets the bytes with which some editors mark a text as UTF-8.</summary>
    private static ReadOnlySpan<byte> EditorMark => [0xEF, 0xBB, 0xBF];

    /// <summary>Reads a list of skills.</summary>
    /// <param name="list">A cursor on the list.</param>
    /// <param name="commands">Whether to include built-in commands and preserve provider prefixes.</param>
    /// <returns>The skills that are installed and switched on.</returns>
    internal static SkillInfo[] ReadSkills(JsonCursor list, bool commands = false)
    {
        var skills = new List<SkillInfo>();
        while (list.MoveNext(out var item))
        {
            // Commands that belong to the agent itself are no reason to choose a node.
            var builtin = item["builtin"u8].Token == JsonTokenType.True || item["source"u8].Is("builtin"u8);
            if ((!commands && builtin) || item["enabled"u8].Token == JsonTokenType.False)
            {
                continue;
            }

            var description = item["description"u8].GetString();
            var name = item["name"u8].GetString();
            skills.Add(new(commands ? name : ReadName(name), description.Length > MaxDescription ? $"{description.AsSpan(0, MaxDescription)}…" : description));
        }

        return [.. skills];
    }

    /// <summary>Reads the model in the settings of an agent's owner.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="product">Where its settings are.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The model, or an empty string when the owner has not chosen one.</returns>
    internal static async Task<string> ReadModelAsync(AgentSpec agent, AgentProduct product, CancellationToken cancellationToken)
    {
        var content = await ReadSettingsAsync(agent, product.HomeVariable, product.Home, "settings.json", cancellationToken).ConfigureAwait(false);
        return content.Length > 0 ? new JsonCursor(content)["model"u8].GetString() : string.Empty;
    }

    /// <summary>Reads the names of MCP servers.</summary>
    /// <param name="servers">A cursor on the object that has a property for each server.</param>
    /// <returns>The servers that are switched on.</returns>
    internal static string[] ReadServers(JsonCursor servers)
    {
        var names = new List<string>();
        while (servers.MoveNext(out var name, out var server))
        {
            if (server["enabled"u8].Token != JsonTokenType.False)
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
        var content = await ReadSettingsAsync(agent, variable, home, name, cancellationToken).ConfigureAwait(false);
        return content.Length > 0 ? ReadServers(new JsonCursor(content)["mcpServers"u8]) : [];
    }

    /// <summary>Reads the name of a skill. Pi writes the kind in front of it, and other agents do not, so the same skill would have two names.</summary>
    /// <param name="name">The name in the list.</param>
    /// <returns>The name of the skill.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string ReadName(string name) => name.StartsWith(SkillKind, StringComparison.Ordinal) ? name[SkillKind.Length..] : name;

    /// <summary>Reads a settings file of an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="variable">The variable that moves the settings folder.</param>
    /// <param name="home">The usual settings folder, relative to the user's folder.</param>
    /// <param name="name">The settings file, relative to the settings folder.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The JSON text, or nothing when there is none.</returns>
    private static async Task<byte[]> ReadSettingsAsync(AgentSpec agent, string variable, string home, string name, CancellationToken cancellationToken)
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
            Clean(content);
            return content.AsSpan().TrimStart(Blanks).IsEmpty ? [] : content;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // The agent may be writing the file. It is read again with the next refresh.
            return [];
        }
    }

    /// <summary>Checks a JSON text and blanks what people add to their settings and agents accept: comments, commas after the last value, and the mark of an editor.</summary>
    /// <param name="text">The text.</param>
    /// <exception cref="JsonException">The text is not JSON.</exception>
    private static void Clean(Span<byte> text)
    {
        if (text.StartsWith(EditorMark))
        {
            text[..EditorMark.Length].Fill((byte)' ');
        }

        var reader = new Utf8JsonReader(text, new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Allow });
        while (reader.Read())
        {
            var start = (int)reader.TokenStartIndex;
            if (reader.TokenType == JsonTokenType.Comment)
            {
                text[start..(int)reader.BytesConsumed].Fill((byte)' ');
            }
            else if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray && text[..start].TrimEnd(Blanks) is [.., (byte)','] before)
            {
                before[^1] = (byte)' ';
            }
        }
    }
}
