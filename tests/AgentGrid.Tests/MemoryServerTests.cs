// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the ephemeral native MCP configurations.</summary>
internal sealed class MemoryServerTests
{
    /// <summary>Expected CLAUDE_CONFIG_DIR value.</summary>
    private const string ClaudeHome = "CLAUDE_CONFIG_DIR";

    /// <summary>Expected .claude.json value.</summary>
    private const string ClaudeSettings = ".claude.json";

    /// <summary>Expected mcpServers value.</summary>
    private const string McpServersValue = "mcpServers";

    /// <summary>The scoped endpoint used by the tests.</summary>
    private const string Endpoint = "http://127.0.0.1:43210/memory/scoped-run";

    /// <summary>Claude gets the same scoped server for new and resumed sessions.</summary>
    /// <param name="session">The previous conversation.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("previous")]
    internal async Task ClaudeMergesMemoryForEveryRun(string session)
    {
        var request = new RunRequest(
            Guid.NewGuid(),
            "agent",
            "agent",
            string.Empty,
            string.Empty,
            PermissionLevel.ReadOnly,
            Path.GetTempPath(),
            string.Empty,
            "task",
            session,
            Guid.Empty,
            0) { MemoryEndpoint = Endpoint };
        var arguments = ClaudeDriver.CreateArguments(request);
        using var document = JsonDocument.Parse(arguments[arguments.IndexOf("--mcp-config") + 1]);
        var server = document.RootElement.GetProperty(McpServersValue).GetProperty(MemoryServer.Name);
        await Assert.That(server.GetProperty("url").GetString()).IsEqualTo(Endpoint);
        await Assert.That(server.GetProperty("type").GetString()).IsEqualTo("http");
        await Assert.That(arguments.Contains("--strict-mcp-config")).IsFalse();
    }

    /// <summary>Codex overrides one leaf, preserving the owner's other servers.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CodexOverridesOnlyScopedServerUrl()
    {
        using var document = Write(static writer => MemoryServer.WriteCodexConfiguration(writer, Endpoint));
        var config = document.RootElement.GetProperty("config");
        await Assert.That(config.GetProperty("mcp_servers.agentgrid_memory.url").GetString()).IsEqualTo(Endpoint);
        await Assert.That(config.GetPropertyCount()).IsEqualTo(1);
    }

    /// <summary>ACP gets HTTP only when its initialization advertised that transport.</summary>
    /// <param name="supported">Whether HTTP is supported.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task AcpHonoursHttpCapabilities(bool supported)
    {
        var json = Encoding.UTF8.GetBytes(supported
            ? """{"agentCapabilities":{"mcpCapabilities":{"http":true}}}"""
            : """{"agentCapabilities":{"mcpCapabilities":{"http":false}}}""");
        var features = AcpFeatures.Read(new(json));
        await Assert.That(features.CanUseHttpMcp).IsEqualTo(supported);
        using var document = Write(writer =>
        {
            writer.WriteStartArray(McpServersValue);
            MemoryServer.WriteAcpServer(writer, features.CanUseHttpMcp ? Endpoint : string.Empty);
            writer.WriteEndArray();
        });
        var servers = document.RootElement.GetProperty(McpServersValue);
        await Assert.That(servers.GetArrayLength()).IsEqualTo(supported ? 1 : 0);
        if (!supported)
        {
            return;
        }

        await Assert.That(servers[0].GetProperty("headers").GetArrayLength()).IsEqualTo(0);
        await Assert.That(servers[0].GetProperty("url").GetString()).IsEqualTo(Endpoint);
    }

    /// <summary>A user-owned server cannot be silently replaced.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReservedNameCollisionFails() =>
        await Assert.That(static () => MemoryServer.EnsureAvailable(["docs", MemoryServer.Name])).Throws<InvalidOperationException>();

    /// <summary>Empty endpoints leave native configuration absent.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EmptyEndpointAddsNoCodexOverride()
    {
        using var document = Write(static writer => MemoryServer.WriteCodexConfiguration(writer, string.Empty));
        await Assert.That(document.RootElement.GetPropertyCount()).IsEqualTo(0);
    }

    /// <summary>Checks BOM-bearing settings in a distinct account home without modifying unrelated servers.</summary>
    /// <param name="collision">Whether the account owns the reserved name.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task ChecksDistinctAccountSettingsWithUtf8Mark(bool collision)
    {
        using var folder = new TestFolder();
        var file = Path.Combine(folder.Path, ClaudeSettings);
        var content = collision ? """{"projects":{"repo":{"mcpServers":{"agentgrid_memory":{"enabled":false}}}}}""" : """{"mcpServers":{"docs":{"url":"http://localhost/docs"}}}""";
        await File.WriteAllTextAsync(file, content, new UTF8Encoding(true));
        var original = await File.ReadAllBytesAsync(file);
        var agent = FakeCopilot.Describe(folder.Path) with { Environment = new Dictionary<string, string> { [ClaudeHome] = folder.Path } };
        if (collision)
        {
            await Assert.That(() => MemoryServer.CheckSettingsAsync(agent, ClaudeHome, string.Empty, ClaudeSettings, CancellationToken.None)).Throws<InvalidOperationException>();
        }
        else
        {
            await MemoryServer.CheckSettingsAsync(agent, ClaudeHome, string.Empty, ClaudeSettings, CancellationToken.None);
        }

        await Assert.That(await File.ReadAllBytesAsync(file)).IsEquivalentTo(original);
    }

    /// <summary>Writes a request fragment inside an object.</summary>
    /// <param name="write">Writes the fragment.</param>
    /// <returns>The parsed object.</returns>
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
