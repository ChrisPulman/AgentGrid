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

    /// <summary>Activity reporting a negotiated ACP transport.</summary>
    internal const string Transport = "Shared memory";

    /// <summary>Native ACP transport was accepted.</summary>
    internal const string Native = "Session uses the scoped HTTP bridge with mediated fallback.";

    /// <summary>ACP fell back to turn mediation.</summary>
    internal const string Mediated = "Session uses policy-controlled mediated memory; native HTTP MCP is unavailable.";

    /// <summary>Collects per-run endpoints while keeping the reserved memory name unique.</summary>
    /// <param name="endpoint">The memory endpoint.</param>
    /// <param name="additional">The shared endpoints.</param>
    /// <returns>The combined endpoints.</returns>
    /// <exception cref="InvalidOperationException">A shared endpoint uses the memory name.</exception>
    internal static Dictionary<string, string> Combine(string endpoint, IReadOnlyDictionary<string, string>? additional)
    {
        var servers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (additional is not null)
        {
            foreach (var server in additional)
            {
                EnsureAvailable([server.Key]);
                servers.Add(server.Key, server.Value);
            }
        }

        if (endpoint.Length > 0)
        {
            servers.Add(Name, endpoint);
        }

        return servers;
    }

    /// <summary>Writes the per-run ACP endpoints.</summary>
    /// <param name="writer">The session writer.</param>
    /// <param name="endpoint">The memory endpoint.</param>
    /// <param name="additional">The shared endpoints.</param>
    internal static void WriteAcpServers(Utf8JsonWriter writer, string endpoint, IReadOnlyDictionary<string, string>? additional)
    {
        foreach (var server in Combine(endpoint, additional))
        {
            WriteAcpEntry(writer, server.Key, server.Value);
        }
    }

    /// <summary>Rejects a name already owned by the user.</summary>
    /// <param name="servers">The configured server names.</param>
    /// <param name="additional">The shared server names reserved for this run.</param>
    /// <exception cref="InvalidOperationException">The reserved server name is already configured.</exception>
    internal static void EnsureAvailable(IEnumerable<string> servers, IReadOnlyDictionary<string, string>? additional = null)
    {
        foreach (var server in servers)
        {
            if (additional is null ? StringComparer.Ordinal.Equals(server, Name) : additional.ContainsKey(server))
            {
                throw new InvalidOperationException("A requested MCP server name is already configured. Rename the existing server before continuing.");
            }
        }
    }

    /// <summary>Checks project MCP settings without changing them.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <param name="additional">The additional servers reserved for this run.</param>
    /// <returns>The pending read.</returns>
    internal static async Task CheckProjectAsync(string folder, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? additional = null)
    {
        for (var directory = new DirectoryInfo(Path.GetFullPath(folder)); directory is not null; directory = directory.Parent)
        {
            var file = Path.Combine(directory.FullName, ".mcp.json");
            if (!File.Exists(file))
            {
                continue;
            }

            await CheckFileAsync(file, additional, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Checks user and project scopes, including disabled servers.</summary>
    /// <param name="agent">The agent's environment.</param>
    /// <param name="variable">The settings-directory override.</param>
    /// <param name="home">The default relative settings directory.</param>
    /// <param name="name">The settings file.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <param name="additional">The additional servers reserved for this run.</param>
    /// <returns>The pending read.</returns>
    internal static Task CheckSettingsAsync(AgentSpec agent, string variable, string home, string name, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? additional = null)
    {
        var folder = agent.Environment.TryGetValue(variable, out var own) ? own : Environment.GetEnvironmentVariable(variable);
        folder = string.IsNullOrEmpty(folder) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), home) : folder;
        return CheckFileAsync(Path.Combine(folder, name), additional, cancellationToken);
    }

    /// <summary>Creates the inline configuration Claude merges into this process.</summary>
    /// <param name="endpoint">The scoped endpoint.</param>
    /// <param name="additional">The shared endpoints.</param>
    /// <returns>The inline JSON configuration.</returns>
    internal static string ClaudeConfiguration(string endpoint, IReadOnlyDictionary<string, string>? additional = null)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("mcpServers");
            foreach (var server in Combine(endpoint, additional))
            {
                writer.WriteStartObject(server.Key);
                writer.WriteString("type", "http");
                writer.WriteString("url", server.Value);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>Writes a single leaf override so Codex keeps other configured servers.</summary>
    /// <param name="writer">The request writer.</param>
    /// <param name="endpoint">The scoped endpoint, or empty for no override.</param>
    /// <param name="additional">The shared endpoints.</param>
    internal static void WriteCodexConfiguration(Utf8JsonWriter writer, string endpoint, IReadOnlyDictionary<string, string>? additional = null)
    {
        if (endpoint.Length == 0 && (additional is null || additional.Count == 0))
        {
            return;
        }

        writer.WriteStartObject("config");
        foreach (var server in Combine(endpoint, additional))
        {
            writer.WriteString($"mcp_servers.{server.Key}.url", server.Value);
        }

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

        WriteAcpEntry(writer, Name, endpoint);
    }

    /// <summary>Writes a named HTTP server.</summary>
    /// <param name="writer">The session writer.</param>
    /// <param name="name">The server name.</param>
    /// <param name="endpoint">The endpoint.</param>
    private static void WriteAcpEntry(Utf8JsonWriter writer, string name, string endpoint)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "http");
        writer.WriteString("name", name);
        writer.WriteString("url", endpoint);
        writer.WriteStartArray("headers");
        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>Checks a settings file without publishing its contents.</summary>
    /// <param name="file">The settings file.</param>
    /// <param name="additional">The additional servers reserved for this run.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The pending read.</returns>
    private static async Task CheckFileAsync(string file, IReadOnlyDictionary<string, string>? additional, CancellationToken cancellationToken)
    {
        if (!File.Exists(file))
        {
            return;
        }

        var content = await File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
        var start = content.AsSpan().StartsWith("\uFEFF"u8) ? "\uFEFF"u8.Length : 0;
        using var document = JsonDocument.Parse(content.AsMemory(start), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        CheckObject(document.RootElement, additional);
    }

    /// <summary>Checks nested project scopes as well as the root server map.</summary>
    /// <param name="element">The settings object.</param>
    /// <param name="additional">The additional servers reserved for this run.</param>
    private static void CheckObject(JsonElement element, IReadOnlyDictionary<string, string>? additional)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.NameEquals("mcpServers") && property.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var server in property.Value.EnumerateObject())
                {
                    EnsureAvailable([server.Name], additional);
                }
            }

            CheckObject(property.Value, additional);
        }
    }
}
