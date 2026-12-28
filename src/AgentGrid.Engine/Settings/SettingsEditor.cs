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
    internal static List<AgentSpec> ListAgents(NodeSettings settings) => AgentLocator.FindAll(settings, AgentProducts.CreateDrivers());

    /// <summary>Adds an agent.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="kind">The agent product.</param>
    /// <param name="name">The name to show.</param>
    /// <param name="options">The options, such as <c>home=folder</c>, <c>path=file</c> or an environment variable.</param>
    /// <returns>The new settings.</returns>
    /// <exception cref="InvalidOperationException">An option is not valid, the name is taken or the program was not found.</exception>
    internal static NodeSettings AddAgent(NodeSettings settings, AgentKind kind, string name, ReadOnlySpan<string> options)
    {
        var agents = CheckName(settings, name);
        var agent = new LocalAgent { Kind = kind, Name = name, Path = agents.Find(agent => agent.Kind == kind && agent.Cloud.Length == 0)?.Path ?? string.Empty };
        foreach (var option in options)
        {
            var split = option.IndexOf('=', StringComparison.Ordinal);
            if (split <= 0)
            {
                throw new InvalidOperationException($"\"{option}\" is not an option. Write name=value.");
            }

            agent = Apply(agent, option[..split], option[(split + 1)..]);
        }

        var program = agent.Cloud.Length > 0 && kind == AgentKind.Copilot ? "The GitHub command line" : kind.ToString();
        return File.Exists(agent.Path)
            ? settings with { Agents = [.. settings.Agents, agent] }
            : throw new InvalidOperationException($"{program} was not found on this machine. Install it, or add path=<file>.");
    }

    /// <summary>Adds an agent of the registry. A package is started with the tool that gets it, and a program has to be installed.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="name">The name in the grid.</param>
    /// <returns>The new settings.</returns>
    /// <exception cref="InvalidOperationException">The program is not installed.</exception>
    internal static NodeSettings AddAgent(NodeSettings settings, RegistryAgent agent, string name)
    {
        _ = CheckName(settings, name);
        if (AgentLocator.FindProgram(agent.Program) is not { } path)
        {
            throw new InvalidOperationException($"{agent.Name} needs {agent.Program}, which was not found on this machine. See {agent.Website}");
        }

        // A product that AgentGrid knows has arguments that make it ask, so they come instead of the ones in the registry.
        var arguments = new List<string>();
        if (agent.Program == "npx")
        {
            arguments.Add("--yes");
        }

        if (agent.Package.Length > 0)
        {
            arguments.Add(agent.Package);
        }

        arguments.AddRange(agent.Kind == AgentKind.Other ? agent.Arguments : AgentProducts.Find(agent.Kind).Arguments);
        return settings with { Agents = [.. settings.Agents, new() { Kind = agent.Kind, Name = name, Path = path, Arguments = [.. arguments], Environment = agent.Environment }] };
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

    /// <summary>Applies an option to a new agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="name">The option.</param>
    /// <param name="value">Its value.</param>
    /// <returns>The agent with the option.</returns>
    private static LocalAgent Apply(LocalAgent agent, string name, string value)
    {
        switch (name)
        {
            case "path":
                {
                    return agent with { Path = value };
                }

            case "home":
                {
                    agent.Environment[FindHomeVariable(agent.Kind)] = Path.GetFullPath(value);
                    return agent;
                }

            case "args":
                {
                    return agent with { Arguments = value.Split(' ', StringSplitOptions.RemoveEmptyEntries) };
                }

            case "cloud":
                {
                    return UseCloud(agent, value);
                }

            default:
                {
                    agent.Environment[name] = value;
                    return agent;
                }
        }
    }

    /// <summary>Lets an agent work in the cloud of its maker.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="environment">The environment there. Copilot has only one, so any word will do.</param>
    /// <returns>The agent with its place.</returns>
    /// <exception cref="InvalidOperationException">The product does not take tasks for its cloud from a program, or the environment is not valid.</exception>
    private static LocalAgent UseCloud(LocalAgent agent, string environment)
    {
        if (agent.Kind is not (AgentKind.Codex or AgentKind.Copilot))
        {
            throw new InvalidOperationException("Only Codex and Copilot take tasks for their cloud from here. For Claude, run a node in its cloud: Settings, Computers, Use a cloud environment.");
        }

        return environment.Length > 0 && (ArgumentGuard.IsSafe(environment) || (agent.Kind == AgentKind.Codex && IsCodexConfiguration(environment)))
            ? agent with { Cloud = environment, Path = agent.Kind == AgentKind.Copilot ? AgentLocator.FindProgram(CopilotCloudDriver.Program) ?? string.Empty : agent.Path }
            : throw new InvalidOperationException("Enter a valid cloud environment identifier.");
    }

    /// <summary>Validates a scoped Codex environment configuration without relaxing the command argument rules.</summary>
    /// <param name="value">The complete environment ID.</param>
    /// <returns>Whether the ID contains the expected account and configuration parts.</returns>
    private static bool IsCodexConfiguration(string value)
    {
        const string separator = "~asenvcfg_";
        var index = value.IndexOf(separator, StringComparison.Ordinal);
        return index > 0 && Guid.TryParseExact(value.AsSpan(0, index), "D", out _)
            && Guid.TryParseExact(value.AsSpan(index + separator.Length), "N", out _);
    }

    /// <summary>Checks that a new agent gets a name of its own.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="name">The name.</param>
    /// <returns>The agents there are.</returns>
    /// <exception cref="InvalidOperationException">The name is empty or taken.</exception>
    private static List<AgentSpec> CheckName(NodeSettings settings, string name)
    {
        var agents = ListAgents(settings);
        return name.Length > 0 && !agents.Exists(agent => IsNamed(agent, name))
            ? agents
            : throw new InvalidOperationException($"An agent needs a name of its own, and \"{name}\" cannot be used.");
    }

    /// <summary>Finds the variable that gives an account its own settings folder.</summary>
    /// <param name="kind">The product.</param>
    /// <returns>The variable.</returns>
    /// <exception cref="InvalidOperationException">The product has none.</exception>
    private static string FindHomeVariable(AgentKind kind) => AgentProducts.GetHomeVariable(kind) is { Length: > 0 } variable
        ? variable
        : throw new InvalidOperationException("AgentGrid does not know how this agent finds its settings folder. Write NAME=value with the variable it uses.");

    /// <summary>Compares the name of an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="name">The name.</param>
    /// <returns>Whether the agent has the name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsNamed(AgentSpec agent, string name) => string.Equals(agent.Name, name, StringComparison.OrdinalIgnoreCase);
}
