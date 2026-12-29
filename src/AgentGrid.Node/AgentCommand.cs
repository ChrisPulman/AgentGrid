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

        if (action == "update")
        {
            return await UpdateAsync(words.IsEmpty ? string.Empty : words.Span[0], output).ConfigureAwait(false);
        }

        return await ConfigureAsync(action, words, output).ConfigureAwait(false);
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

    /// <summary>Lists or modifies the accounts of this node.</summary>
    /// <param name="action">The requested action.</param>
    /// <param name="words">The supplied options.</param>
    /// <param name="output">The command output.</param>
    /// <returns>The command result.</returns>
    /// <exception cref="InvalidOperationException">The account does not exist.</exception>
    private static async Task<int> ConfigureAsync(string action, ReadOnlyMemory<string> words, TextWriter output)
    {
        var store = new NodeStore(AgentGridPaths.Node);
        var settings = store.LoadSettings();
        var name = words.IsEmpty ? string.Empty : words.Span[0];
        if (action is "login" or "status")
        {
            var profile = SettingsEditor.ListAgents(settings).Find(agent => agent.IsAccountProfile
                && (agent.Id == name || agent.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                ?? throw new InvalidOperationException("Choose an account profile from agent list.");
            return await AccountProfiles.AuthenticateAsync(profile, action == "login").ConfigureAwait(false);
        }

        var changed = await ChangeAsync(settings, action, name, words).ConfigureAwait(false);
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

    /// <summary>Changes the agents in the settings.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="action">What to do.</param>
    /// <param name="name">The name of the agent.</param>
    /// <param name="words">All words after the action.</param>
    /// <returns>The settings, or null when there is no such agent.</returns>
    /// <exception cref="InvalidOperationException">The action is not known.</exception>
    private static async Task<NodeSettings?> ChangeAsync(NodeSettings settings, string action, string name, ReadOnlyMemory<string> words) =>
        action switch
        {
            "list" or "" => settings,
            "add" => await AddAsync(settings, words).ConfigureAwait(false),
            "profile" => CreateProfile(settings, words.Span),
            "remove" => SettingsEditor.RemoveAgent(settings, name),
            "enable" => SettingsEditor.EnableAgent(settings, name, isEnabled: true),
            "disable" => SettingsEditor.EnableAgent(settings, name, isEnabled: false),
            _ => throw new InvalidOperationException("Use agent list, install, update, registry, add, profile, login, status, remove, enable or disable."),
        };

    /// <summary>Registers an account without activating it before sign-in.</summary>
    /// <param name="settings">The current node.</param>
    /// <param name="words">Provider, name and optional executable path.</param>
    /// <returns>The updated settings.</returns>
    /// <exception cref="InvalidOperationException">The arguments are incomplete or invalid.</exception>
    private static NodeSettings CreateProfile(NodeSettings settings, ReadOnlySpan<string> words)
    {
        const string prefix = "path=";
        if (words.Length is < NewAgentWords or > NewAgentWords + 1
            || !Enum.TryParse<AgentKind>(words[0], ignoreCase: true, out var kind)
            || (words.Length > NewAgentWords && !words[NewAgentWords].StartsWith(prefix, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("Use agent profile <codex|claude> <name> [path=<file>].");
        }

        var path = words.Length > NewAgentWords ? words[NewAgentWords][prefix.Length..] : null;
        return AccountProfiles.Create(new(AgentGridPaths.Node), settings, kind, words[1].Trim(), path);
    }

    /// <summary>Installs the newest version of an agent, or shows which agents have a newer one.</summary>
    /// <param name="name">The name of the agent, or an empty string for the list.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    private static async Task<int> UpdateAsync(string name, TextWriter output)
    {
        var settings = new OwnerSettings(new(AgentGridPaths.Node));
        var drivers = AgentProducts.CreateDrivers();
        var agents = AgentLocator.FindAll(settings.Current, drivers);
        if (name.Length == 0)
        {
            foreach (var agent in agents.FindAll(static agent => agent.Cloud.Length == 0))
            {
                await output.WriteLineAsync(await DescribeUpdateAsync(agent).ConfigureAwait(false)).ConfigureAwait(false);
            }

            return 0;
        }

        if (agents.Find(agent => agent.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } found)
        {
            await output.WriteLineAsync($"There is no agent \"{name}\" to update.").ConfigureAwait(false);
            return 1;
        }

        using var installer = new AgentInstaller(settings, drivers, PackageInstaller.InstallAsync);
        var updater = new AgentUpdater(installer, settings, drivers, new(PackageInstaller.InstallAsync, AgentUpdates.FindAsync), static (_, _) => true);
        await output.WriteLineAsync($"Updating {found.Name}. This can take a few minutes.").ConfigureAwait(false);
        await output.WriteLineAsync(await updater.UpdateAsync(found.Id, CancellationToken.None).ConfigureAwait(false)).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Describes whether there is a newer version of an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>The description.</returns>
    private static async Task<string> DescribeUpdateAsync(AgentSpec agent)
    {
        string version;
        try
        {
            version = await AgentVersion.ReadAsync(agent, CancellationToken.None).ConfigureAwait(false);
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            return $"{agent.Name}: cannot be started. {exception.Message}";
        }

        var update = await AgentUpdates.FindAsync(agent, version, CancellationToken.None).ConfigureAwait(false);
        return update.Version.Length == 0
            ? $"{agent.Name} {version}: no newer version found"
            : $"{agent.Name} {version}: {update.Version} is available. {(update.Command.Length > 0 ? $"It is installed with: {update.Command}" : "Update it in the way it was installed.")}";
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
        var profile = agent.IsAccountProfile ? $" · account profile · agentgrid-node agent login {agent.Id}" : string.Empty;
        return $"[{state}] {agent.Name} ({agent.Kind}{(agent.Cloud.Length > 0 ? $" in the cloud, {agent.Cloud}" : string.Empty)}) {agent.Path}{variables}{profile}";
    }
}
