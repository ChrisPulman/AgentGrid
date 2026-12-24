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
        if (action == "registry")
        {
            await ListRegistryAsync(words.IsEmpty ? string.Empty : words.Span[0], output).ConfigureAwait(false);
            return 0;
        }

        if (action == "install")
        {
            return await InstallAsync(words.IsEmpty ? string.Empty : words.Span[0], output).ConfigureAwait(false);
        }

        var store = new NodeStore(AgentGridPaths.Node);
        var settings = store.LoadSettings();
        var name = words.IsEmpty ? string.Empty : words.Span[0];
        var changed = action switch
        {
            "list" or "" => settings,
            "add" => await AddAsync(settings, words).ConfigureAwait(false),
            "remove" => SettingsEditor.RemoveAgent(settings, name),
            "enable" => SettingsEditor.EnableAgent(settings, name, isEnabled: true),
            "disable" => SettingsEditor.EnableAgent(settings, name, isEnabled: false),
            _ => throw new InvalidOperationException("Use agent list, install, registry, add, remove, enable or disable."),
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
            await output.WriteLineAsync("No agents were found. Install one, for example with agentgrid-node agent install claude, and sign in to it.").ConfigureAwait(false);
        }
    }

    /// <summary>Adds an agent of a known product, or one of the public registry.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="words">The product, the name and the options.</param>
    /// <returns>The new settings.</returns>
    /// <exception cref="InvalidOperationException">The command is not complete, or the product is not known.</exception>
    internal static async Task<NodeSettings> AddAsync(NodeSettings settings, ReadOnlyMemory<string> words)
    {
        if (words.Length < NewAgentWords)
        {
            throw new InvalidOperationException("Write agent add <product> <name>.");
        }

        var (product, name) = (words.Span[0], words.Span[1]);
        if (Enum.TryParse<AgentKind>(product, ignoreCase: true, out var kind) && AgentProducts.Kinds.Contains(kind))
        {
            return SettingsEditor.AddAgent(settings, kind, name, words.Span[NewAgentWords..]);
        }

        var known = await AgentRegistry.LoadAsync(CancellationToken.None).ConfigureAwait(false);
        return known.Find(agent => agent.Id == product) is { } found
            ? SettingsEditor.AddAgent(settings, found, name)
            : throw new InvalidOperationException($"\"{product}\" is not known. Use {string.Join(", ", AgentProducts.Kinds).ToLowerInvariant()} or a name from agent registry.");
    }

    /// <summary>Installs an agent that is missing, or lists the ones that are.</summary>
    /// <param name="product">The product, or an empty string for the list.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> InstallAsync(string product, TextWriter output)
    {
        var settings = new OwnerSettings(new(AgentGridPaths.Node));
        var drivers = AgentProducts.CreateDrivers();
        if (!Enum.TryParse<AgentKind>(product, ignoreCase: true, out var kind))
        {
            foreach (var offer in AgentInstaller.FindMissing(settings.Current, drivers))
            {
                var way = offer.CanInstall ? $"agentgrid-node agent install {offer.Kind.ToString().ToLowerInvariant()}" : $"no installer for this system, see {offer.Page}";
                await output.WriteLineAsync($"{offer.Name}: {way}").ConfigureAwait(false);
            }

            return product.Length == 0 ? 0 : 1;
        }

        using var installer = new AgentInstaller(settings, drivers, PackageInstaller.InstallAsync);
        await output.WriteLineAsync("Running the installer of the agent's maker. This can take a few minutes, and it means that you accept the maker's terms.").ConfigureAwait(false);
        await output.WriteLineAsync(await installer.InstallAsync(kind, CancellationToken.None).ConfigureAwait(false)).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Shows the agents of the public registry.</summary>
    /// <param name="text">What to search for, or an empty string.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>A task that ends when the list is shown.</returns>
    private static async Task ListRegistryAsync(string text, TextWriter output)
    {
        foreach (var agent in await AgentRegistry.LoadAsync(CancellationToken.None).ConfigureAwait(false))
        {
            if (agent.Fits(text))
            {
                await output.WriteLineAsync($"{agent.Id}: {agent.Name}. {agent.Description} ({(agent.Package.Length > 0 ? "gets" : "needs")} {agent.Program} {agent.Package})").ConfigureAwait(false);
            }
        }
    }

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
