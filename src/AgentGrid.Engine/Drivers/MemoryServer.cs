// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;

namespace AgentGrid.Engine.Drivers;

/// <summary>Builds process-local MCP configuration without changing the owner's servers.</summary>
internal static class MemoryServer
{
    /// <summary>The reserved name of the scoped memory server.</summary>
    internal const string Name = "agentgrid_memory";

    /// <summary>Rejects a name already owned by the user.</summary>
    /// <param name="servers">The configured server names.</param>
    /// <exception cref="InvalidOperationException">The reserved server name is already configured.</exception>
    internal static void EnsureAvailable(IEnumerable<string> servers)
    {
        foreach (var server in servers)
        {
            if (StringComparer.Ordinal.Equals(server, Name))
            {
                throw new InvalidOperationException("The MCP server name agentgrid_memory is reserved for this run. Rename the existing server before continuing.");
            }
        }
    }

    /// <summary>Checks project MCP settings without changing them.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The pending read.</returns>
    internal static async Task CheckProjectAsync(string folder, CancellationToken cancellationToken)
    {
        for (var directory = new DirectoryInfo(Path.GetFullPath(folder)); directory is not null; directory = directory.Parent)
        {
            var file = Path.Combine(directory.FullName, ".mcp.json");
            if (!File.Exists(file))
            {
                continue;
            }

            await CheckFileAsync(file, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Checks user and project scopes, including disabled servers.</summary>
    /// <param name="agent">The agent's environment.</param>
    /// <param name="variable">The settings-directory override.</param>
    /// <param name="home">The default relative settings directory.</param>
    /// <param name="name">The settings file.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The pending read.</returns>
    internal static Task CheckSettingsAsync(AgentSpec agent, string variable, string home, string name, CancellationToken cancellationToken)
    {
        var folder = agent.Environment.TryGetValue(variable, out var own) ? own : Environment.GetEnvironmentVariable(variable);
        folder = string.IsNullOrEmpty(folder) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), home) : folder;
        return CheckFileAsync(Path.Combine(folder, name), cancellationToken);
    }

    /// <summary>Creates the inline configuration Claude merges into this process.</summary>
    /// <param name="endpoint">The scoped endpoint.</param>
    /// <returns>The inline JSON configuration.</returns>
    internal static string ClaudeConfiguration(string endpoint)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("mcpServers");
            writer.WriteStartObject(Name);
            writer.WriteString("type", "http");
            writer.WriteString("url", endpoint);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Writes a single leaf override so Codex keeps other configured servers.</summary>
    /// <param name="writer">The request writer.</param>
    /// <param name="endpoint">The scoped endpoint, or empty for no override.</param>
    internal static void WriteCodexConfiguration(Utf8JsonWriter writer, string endpoint)
    {
        if (endpoint.Length == 0)
        {
            return;
        }

        writer.WriteStartObject("config");
        writer.WriteString($"mcp_servers.{Name}.url", endpoint);
        writer.WriteEndObject();
    }

    /// <summary>Writes an ACP v1 HTTP server, including its required empty headers.</summary>
    /// <param name="writer">The session writer.</param>
    /// <param name="endpoint">The scoped endpoint, or empty when unsupported.</param>
    internal static void WriteAcpServer(Utf8JsonWriter writer, string endpoint)
    {
        if (endpoint.Length == 0)
        {
            return;
        }

        writer.WriteStartObject();
        writer.WriteString("type", "http");
        writer.WriteString("name", Name);
        writer.WriteString("url", endpoint);
        writer.WriteStartArray("headers");
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>Checks a settings file without publishing its contents.</summary>
    /// <param name="file">The settings file.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The pending read.</returns>
    private static async Task CheckFileAsync(string file, CancellationToken cancellationToken)
    {
        if (!File.Exists(file))
        {
            return;
        }

        var content = await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
        var start = content.AsSpan().StartsWith("\uFEFF"u8) ? "\uFEFF"u8.Length : 0;
        using var document = JsonDocument.Parse(content.AsMemory(start), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        CheckObject(document.RootElement);
    }

    /// <summary>Checks nested project scopes as well as the root server map.</summary>
    /// <param name="element">The settings object.</param>
    private static void CheckObject(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.NameEquals("mcpServers") && property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty(Name, out _))
            {
                EnsureAvailable([Name]);
            }

            CheckObject(property.Value);
        }
    }
}
