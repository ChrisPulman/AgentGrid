// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Engine.Settings;

/// <summary>Changes the owner's settings. Every method returns new settings and leaves the old ones alone.</summary>
internal static class SettingsEditor
{
    /// <summary>The highest processor percentage.</summary>
    private const int FullLoad = 100;

    /// <summary>Lists every agent of this machine, including the ones that are turned off.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The agents.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static List<AgentSpec> ListAgents(NodeSettings settings) => AgentLocator.FindAll(settings, [new ClaudeDriver(), new CodexDriver()]);

    /// <summary>Adds an agent.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="kind">The agent product.</param>
    /// <param name="name">The name to show.</param>
    /// <param name="options">The options, such as <c>home=folder</c>, <c>path=file</c> or an environment variable.</param>
    /// <returns>The new settings.</returns>
    /// <exception cref="InvalidOperationException">An option is not valid, the name is taken or the program was not found.</exception>
    internal static NodeSettings AddAgent(NodeSettings settings, AgentKind kind, string name, ReadOnlySpan<string> options)
    {
        var agents = ListAgents(settings);
        if (name.Length == 0 || agents.Exists(agent => IsNamed(agent, name)))
        {
            throw new InvalidOperationException($"An agent needs a name of its own, and \"{name}\" cannot be used.");
        }

        var path = agents.Find(agent => agent.Kind == kind)?.Path ?? string.Empty;
        var environment = new Dictionary<string, string>();
        foreach (var option in options)
        {
            var split = option.IndexOf('=', StringComparison.Ordinal);
            if (split <= 0)
            {
                throw new InvalidOperationException($"\"{option}\" is not an option. Write name=value.");
            }

            var value = option[(split + 1)..];
            switch (option[..split])
            {
                case "path":
                    {
                        path = value;
                        break;
                    }

                case "home":
                    {
                        environment[GetHomeVariable(kind)] = Path.GetFullPath(value);
                        break;
                    }

                default:
                    {
                        environment[option[..split]] = value;
                        break;
                    }
            }
        }

        return File.Exists(path)
            ? settings with { Agents = [.. settings.Agents, new() { Kind = kind, Name = name, Path = path, Environment = environment }] }
            : throw new InvalidOperationException($"{kind} was not found on this machine. Install it, or add path=<file>.");
    }

    /// <summary>Removes an agent that was added by hand.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="name">The agent's name.</param>
    /// <returns>The new settings, or <see langword="null"/> when no added agent has the name.</returns>
    internal static NodeSettings? RemoveAgent(NodeSettings settings, string name)
    {
        var kept = Array.FindAll(settings.Agents, agent => !string.Equals(agent.Name, name, StringComparison.OrdinalIgnoreCase));
        return kept.Length == settings.Agents.Length ? null : settings with { Agents = kept };
    }

    /// <summary>Turns an agent on or off.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="name">The agent's name.</param>
    /// <param name="isEnabled">Whether the grid may use it.</param>
    /// <returns>The new settings, or <see langword="null"/> when no agent has the name.</returns>
    internal static NodeSettings? EnableAgent(NodeSettings settings, string name, bool isEnabled)
    {
        if (ListAgents(settings).Find(agent => IsNamed(agent, name)) is not { } found)
        {
            return null;
        }

        var others = Array.FindAll(settings.DisabledAgents, id => id != found.Id);
        return settings with { DisabledAgents = isEnabled ? others : [.. others, found.Id] };
    }

    /// <summary>Changes one of the limits.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="name">The limit: agents, cpu or memory.</param>
    /// <param name="value">The new value.</param>
    /// <returns>The new settings, or <see langword="null"/> when there is no such limit or the value makes no sense.</returns>
    internal static NodeSettings? SetLimit(NodeSettings settings, string name, int value)
    {
        var limits = (name, value) switch
        {
            ("agents", > 0) => settings.Limits with { MaxAgents = value },
            ("cpu", > 0 and <= FullLoad) => settings.Limits with { MaxCpuPercent = value },
            ("memory", >= 0) => settings.Limits with { ReserveMemoryMegabytes = value },
            _ => null,
        };
        return limits is null ? null : settings with { Limits = limits };
    }

    /// <summary>Gets the variable that gives an agent a settings folder, and so an account, of its own.</summary>
    /// <param name="kind">The agent product.</param>
    /// <returns>The variable.</returns>
    private static string GetHomeVariable(AgentKind kind) => kind == AgentKind.Codex ? "CODEX_HOME" : "CLAUDE_CONFIG_DIR";

    /// <summary>Compares the name of an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="name">The name.</param>
    /// <returns>Whether the agent has the name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsNamed(AgentSpec agent, string name) => string.Equals(agent.Name, name, StringComparison.OrdinalIgnoreCase);
}
