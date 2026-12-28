// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks named per-run MCP configuration beside scoped memory.</summary>
internal sealed class SharedAdapterTests
{
    /// <summary>Expected pair size.</summary>
    private const int PairSize = 2;

    /// <summary>The shared server name.</summary>
    private const string SharedName = "shared_docs";

    /// <summary>The shared local endpoint.</summary>
    private const string SharedEndpoint = "http://127.0.0.1:43210/shared/run";

    /// <summary>The memory local endpoint.</summary>
    private const string MemoryEndpoint = "http://127.0.0.1:43210/memory/run";

    /// <summary>The JSON server map member.</summary>
    private const string McpServers = "mcpServers";

    /// <summary>Claude includes shared servers with or without scoped memory.</summary>
    /// <param name="memory">The optional memory endpoint.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments(MemoryEndpoint)]
    internal async Task ClaudeMergesNamedServers(string memory)
    {
        using var document = JsonDocument.Parse(MemoryServer.ClaudeConfiguration(memory, new Dictionary<string, string> { [SharedName] = SharedEndpoint }));
        var servers = document.RootElement.GetProperty(McpServers);
        await Assert.That(servers.GetProperty(SharedName).GetProperty("url").GetString()).IsEqualTo(SharedEndpoint);
        await Assert.That(servers.TryGetProperty(MemoryServer.Name, out _)).IsEqualTo(memory.Length > 0);
    }

    /// <summary>Codex overrides individual URL leaves without replacing the owner's map.</summary>
    /// <param name="memory">The optional memory endpoint.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments(MemoryEndpoint)]
    internal async Task CodexMergesNamedServers(string memory)
    {
        using var document = Write(writer => MemoryServer.WriteCodexConfiguration(writer, memory, new Dictionary<string, string> { [SharedName] = SharedEndpoint }));
        var config = document.RootElement.GetProperty("config");
        await Assert.That(config.GetProperty("mcp_servers.shared_docs.url").GetString()).IsEqualTo(SharedEndpoint);
        await Assert.That(config.TryGetProperty("mcp_servers.agentgrid_memory.url", out _)).IsEqualTo(memory.Length > 0);
        await Assert.That(config.GetPropertyCount()).IsEqualTo(memory.Length > 0 ? PairSize : 1);
    }

    /// <summary>ACP receives named HTTP endpoints and required headers.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AcpKeepsMemoryBesideSharedServers()
    {
        using var document = Write(static writer =>
        {
            writer.WriteStartArray(McpServers);
            MemoryServer.WriteAcpServers(writer, MemoryEndpoint, new Dictionary<string, string> { [SharedName] = SharedEndpoint });
            writer.WriteEndArray();
        });
        var servers = document.RootElement.GetProperty(McpServers);
        await Assert.That(servers.GetArrayLength()).IsEqualTo(PairSize);
        await Assert.That(servers[0].GetProperty("name").GetString()).IsEqualTo(SharedName);
        await Assert.That(servers[0].GetProperty("headers").GetArrayLength()).IsEqualTo(0);
        await Assert.That(servers[1].GetProperty("name").GetString()).IsEqualTo(MemoryServer.Name);
    }

    /// <summary>Disabled native servers still own their names and settings remain untouched.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SharedNameCollisionIncludesDisabledSettings()
    {
        using var folder = new TestFolder();
        const string settings = ".claude.json";
        const string variable = "CLAUDE_CONFIG_DIR";
        const string content = """{"projects":{"repo":{"mcpServers":{"shared_docs":{"enabled":false}}}}}""";
        var file = Path.Combine(folder.Path, settings);
        await File.WriteAllTextAsync(file, content);
        var agent = FakeCopilot.Describe(folder.Path) with { Environment = new Dictionary<string, string> { [variable] = folder.Path } };
        var shared = new Dictionary<string, string> { [SharedName] = SharedEndpoint };
        await Assert.That(() => MemoryServer.CheckSettingsAsync(agent, variable, string.Empty, settings, CancellationToken.None, shared)).Throws<InvalidOperationException>();
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(content);
    }

    /// <summary>The reserved memory name cannot be replaced by a shared endpoint.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SharedServersCannotReplaceMemory() =>
        await Assert.That(static () => MemoryServer.Combine(MemoryEndpoint, new Dictionary<string, string> { [MemoryServer.Name] = SharedEndpoint })).Throws<InvalidOperationException>();

    /// <summary>Writes one request fragment.</summary>
    /// <param name="write">Writes the fragment.</param>
    /// <returns>The parsed request.</returns>
    private static JsonDocument Write(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        return JsonDocument.Parse(stream.ToArray());
    }
}
