// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Node;

/// <summary>Lists, adds, removes and switches the agents of this machine.</summary>
internal static class AgentCommand
{
    /// <summary>The number of words that name a new agent: its product and its name.</summary>
    private const int NewAgentWords = 2;

    /// <summary>Runs the command.</summary>
    /// <param name="action">What to do.</param>
    /// <param name="words">The rest of the command.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="InvalidOperationException">The action is not known.</exception>
    internal static async Task<int> RunAsync(string action, ReadOnlyMemory<string> words, TextWriter output)
    {
        var store = new NodeStore(AgentGridPaths.Node);
        var settings = store.LoadSettings();
        var name = words.IsEmpty ? string.Empty : words.Span[0];
        var changed = action switch
        {
            "list" or "" => settings,
            "add" => Add(settings, words.Span),
            "remove" => SettingsEditor.RemoveAgent(settings, name),
            "enable" => SettingsEditor.EnableAgent(settings, name, isEnabled: true),
            "disable" => SettingsEditor.EnableAgent(settings, name, isEnabled: false),
            _ => throw new InvalidOperationException("Use agent list, add, remove, enable or disable."),
        };
        if (changed is null)
        {
            await output.WriteLineAsync($"There is no agent \"{name}\" to {action}. An agent that was found and not added can only be disabled.").ConfigureAwait(false);
            return 1;
        }

        if (!ReferenceEquals(changed, settings))
        {
            store.SaveSettings(changed);
        }

        await ListAsync(changed, output).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Shows the agents.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>A task that ends when the list is shown.</returns>
    internal static async Task ListAsync(NodeSettings settings, TextWriter output)
    {
        var agents = SettingsEditor.ListAgents(settings);
        foreach (var agent in agents)
        {
            await output.WriteLineAsync(Describe(agent, settings)).ConfigureAwait(false);
        }

        if (agents.Count == 0)
        {
            await output.WriteLineAsync("No agents were found. Install Claude Code or Codex and sign in to it.").ConfigureAwait(false);
        }
    }

    /// <summary>Reads the product of an agent.</summary>
    /// <param name="text">The product's name.</param>
    /// <returns>The product.</returns>
    /// <exception cref="InvalidOperationException">The product is not supported.</exception>
    internal static AgentKind ReadKind(string text) => Enum.TryParse<AgentKind>(text, ignoreCase: true, out var kind) && Enum.IsDefined(kind)
        ? kind
        : throw new InvalidOperationException($"\"{text}\" is not supported. Use claude or codex.");

    /// <summary>Adds an agent.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="words">The product, the name and the options.</param>
    /// <returns>The new settings.</returns>
    /// <exception cref="InvalidOperationException">The command is not complete.</exception>
    private static NodeSettings Add(NodeSettings settings, ReadOnlySpan<string> words) => words.Length < NewAgentWords
        ? throw new InvalidOperationException("Write agent add <claude|codex> <name>.")
        : SettingsEditor.AddAgent(settings, ReadKind(words[0]), words[1], words[NewAgentWords..]);

    /// <summary>Describes an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="settings">The settings.</param>
    /// <returns>The description.</returns>
    private static string Describe(AgentSpec agent, NodeSettings settings)
    {
        var state = settings.DisabledAgents.Contains(agent.Id) ? "off" : "on ";
        var variables = string.Concat(Array.ConvertAll([.. agent.Environment.Keys], static key => $" {key}"));
        return $"[{state}] {agent.Name} ({agent.Kind}) {agent.Path}{variables}";
    }
}
