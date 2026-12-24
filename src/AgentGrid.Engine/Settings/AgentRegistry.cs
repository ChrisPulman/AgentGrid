// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Frozen;
using System.Runtime.InteropServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Engine.Settings;

/// <summary>Reads the public registry for the Agent Client Protocol. It is only asked when the owner looks at it.</summary>
internal static class AgentRegistry
{
    /// <summary>The largest list to accept.</summary>
    private const int MaxSize = 8 * 1024 * 1024;

    /// <summary>The address of the registry.</summary>
    private static readonly Uri _address = new("https://cdn.agentclientprotocol.com/registry/v1/latest/registry.json");

    /// <summary>Loads the list. It sends nothing about this machine.</summary>
    private static readonly HttpClient _client = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = MaxSize };

    /// <summary>The agents AgentGrid knows better than the registry does. Some of them have a driver of their own, so the registry's wrapper is not needed.</summary>
    private static readonly FrozenDictionary<string, AgentKind> _known = new Dictionary<string, AgentKind>
    {
        ["claude-acp"] = AgentKind.Claude,
        ["codex-acp"] = AgentKind.Codex,
        ["pi-acp"] = AgentKind.Pi,
        ["github-copilot-cli"] = AgentKind.Copilot,
        ["grok-build"] = AgentKind.Grok,
        ["opencode"] = AgentKind.OpenCode,
        ["antigravity-acp"] = AgentKind.Antigravity,
        ["muse-code"] = AgentKind.Muse,
        ["kiro"] = AgentKind.Kiro,
    }.ToFrozenDictionary();

    /// <summary>Loads the agents.</summary>
    /// <param name="cancellationToken">Stops the download.</param>
    /// <returns>The agents this machine can run, ordered by name.</returns>
    /// <exception cref="IOException">The registry cannot be read.</exception>
    internal static async Task<List<RegistryAgent>> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            return Read(await _client.GetByteArrayAsync(_address, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception exception) when (exception is HttpRequestException or System.Text.Json.JsonException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new IOException($"The registry of agents cannot be read. {exception.Message}", exception);
        }
    }

    /// <summary>Reads the list.</summary>
    /// <param name="content">The list.</param>
    /// <returns>The agents this machine can run, ordered by name.</returns>
    internal static List<RegistryAgent> Read(ReadOnlySpan<byte> content)
    {
        var agents = new List<RegistryAgent>();
        var platform = GetPlatform();
        var list = new JsonCursor(content)["agents"u8];
        while (list.MoveNext(out var item))
        {
            var id = item[JsonNames.Id].GetString();
            var kind = _known.GetValueOrDefault(id, AgentKind.Other);
            if (kind is not (AgentKind.Claude or AgentKind.Codex or AgentKind.Pi) && ChooseWay(item["distribution"u8], platform) is { } way)
            {
                agents.Add(way with
                {
                    Id = id,
                    Kind = kind,
                    Program = way.Package.Length == 0 && kind != AgentKind.Other ? AgentProducts.Find(kind).Command : way.Program,
                    Name = item["name"u8].GetString(),
                    Description = item["description"u8].GetString(),
                    Website = ReadWebsite(item),
                });
            }
        }

        agents.Sort(static (left, right) => string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
        return agents;
    }

    /// <summary>Reads the best address to learn more.</summary>
    /// <param name="item">The agent.</param>
    /// <returns>The address.</returns>
    private static string ReadWebsite(JsonCursor item)
    {
        var website = item["website"u8].GetString();
        return website.Length > 0 ? website : item["repository"u8].GetString();
    }

    /// <summary>Reads how to start an agent. A package is best, since its tool gets it by itself.</summary>
    /// <param name="ways">The ways.</param>
    /// <param name="platform">The name of this machine's system.</param>
    /// <returns>The way, or null when the agent does not run here.</returns>
    private static RegistryAgent? ChooseWay(JsonCursor ways, string platform)
    {
        if (ways["npx"u8].Exists)
        {
            return ReadWay(ways["npx"u8], "npx");
        }

        if (ways["uvx"u8].Exists)
        {
            return ReadWay(ways["uvx"u8], "uvx");
        }

        var programs = ways["binary"u8];
        while (programs.MoveNext(out var name, out var program))
        {
            if (name == platform)
            {
                return ReadWay(program, Path.GetFileNameWithoutExtension(program["cmd"u8].GetString().Replace('\\', '/')));
            }
        }

        return null;
    }

    /// <summary>Reads one way to start an agent.</summary>
    /// <param name="way">The way.</param>
    /// <param name="program">The program to start.</param>
    /// <returns>An agent that only knows how it is started.</returns>
    private static RegistryAgent ReadWay(JsonCursor way, string program)
    {
        var variables = new Dictionary<string, string>();
        var list = way["env"u8];
        while (list.MoveNext(out var name, out var value))
        {
            variables[name] = value.GetString();
        }

        return new(string.Empty, AgentKind.Other, string.Empty, string.Empty, string.Empty, program, way["package"u8].GetString(), JsonLists.ReadStrings(way["args"u8]), variables);
    }

    /// <summary>Gets the registry's name for this machine's system.</summary>
    /// <returns>The name.</returns>
    private static string GetPlatform()
    {
        var system = OperatingSystem.IsWindows() ? "windows" : "linux";
        system = OperatingSystem.IsMacOS() ? "darwin" : system;
        return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? $"{system}-aarch64" : $"{system}-x86_64";
    }
}
