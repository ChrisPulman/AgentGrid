// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;
using AgentGrid.Node.Service;

namespace AgentGrid.Node;

/// <summary>Sets a node up by asking a few questions. An empty answer keeps what is there.</summary>
/// <param name="output">Receives the questions.</param>
/// <param name="input">Provides the answers.</param>
/// <param name="tailnet">The private network.</param>
internal sealed class SetupWizard(TextWriter output, TextReader input, ITailnet tailnet)
{
    /// <summary>Comes before the command in an advice.</summary>
    private const string CommandStart = "run: ";

    /// <summary>Asks the questions, saves the answers and offers to install the service.</summary>
    /// <returns>Zero on success.</returns>
    internal async Task<int> RunAsync()
    {
        var store = new NodeStore(AgentGridPaths.Node);
        var settings = await AskAsync(store.LoadSettings()).ConfigureAwait(false);
        store.SaveSettings(settings);
        await output.WriteLineAsync("Saved.").ConfigureAwait(false);
        if (await ConfirmAsync("Run the node every time this computer starts?", isDefault: !await ServiceManager.IsInstalledAsync().ConfigureAwait(false)).ConfigureAwait(false))
        {
            var result = await ServiceManager.InstallAsync(string.Empty, string.Empty, output).ConfigureAwait(false);
            if (result != 0)
            {
                return result;
            }
        }

        await AskFirewallAsync(settings).ConfigureAwait(false);
        return await ConfirmAsync("Create a pairing code for a master now?", isDefault: false).ConfigureAwait(false)
            ? await NodeCommands.RunAsync(["pair"], output).ConfigureAwait(false)
            : 0;
    }

    /// <summary>Asks for every setting.</summary>
    /// <param name="settings">The settings so far.</param>
    /// <returns>The new settings.</returns>
    internal async Task<NodeSettings> AskAsync(NodeSettings settings)
    {
        var name = await AskAsync("Name of this node", settings.Name).ConfigureAwait(false);
        var folder = await AskAsync("Folder agents work in when a task names none", settings.DefaultFolder).ConfigureAwait(false);
        var isOpen = await ConfirmAsync("Accept masters and nodes on other computers?", settings.Address != NodeSettings.LoopbackAddress).ConfigureAwait(false);
        var openAddress = settings.Address == NodeSettings.LoopbackAddress ? NodeSettings.AnyAddress : settings.Address;
        settings = settings with { Name = name, DefaultFolder = folder, Address = isOpen ? openAddress : NodeSettings.LoopbackAddress };
        settings = isOpen ? await AskNetworkAsync(settings).ConfigureAwait(false) : settings;

        var most = await AskNumberAsync("Agents that may run at the same time", settings.Limits.MaxAgents).ConfigureAwait(false);
        settings = SettingsEditor.SetLimit(settings, "agents", most) ?? settings;
        var level = await AskAsync("Most access a master may ask for (ReadOnly, Supervised, AutoEdit, Full)", settings.Limits.MaxPermission.ToString()).ConfigureAwait(false);
        if (Enum.TryParse<PermissionLevel>(level, ignoreCase: true, out var permission) && Enum.IsDefined(permission))
        {
            settings = settings with { Limits = settings.Limits with { MaxPermission = permission } };
        }

        var awake = await AskAsync("Keep this computer from sleeping (Working, Always, Never)", settings.Awake.ToString()).ConfigureAwait(false);
        if (Enum.TryParse<AwakeMode>(awake, ignoreCase: true, out var mode) && Enum.IsDefined(mode))
        {
            settings = settings with { Awake = mode };
        }

        settings = settings with { AllowsInstalls = await ConfirmAsync("May masters install agents that are missing here?", settings.AllowsInstalls).ConfigureAwait(false) };
        settings = await AskAgentsAsync(settings).ConfigureAwait(false);
        while (await ConfirmAsync("Add another agent, such as a second account?", isDefault: false).ConfigureAwait(false))
        {
            settings = await AddAgentAsync(settings).ConfigureAwait(false);
        }

        return settings;
    }

    /// <summary>Asks how other computers reach this one, and sets that up.</summary>
    /// <param name="settings">The settings so far.</param>
    /// <returns>The new settings.</returns>
    private async Task<NodeSettings> AskNetworkAsync(NodeSettings settings)
    {
        if (!await ConfirmAsync("Connect them with Tailscale, so that they can be anywhere? Say no when all are in one local network.", settings.IsPrivate).ConfigureAwait(false))
        {
            return settings with { IsPrivate = false };
        }

        try
        {
            if (await new NetworkCommand(tailnet, output).ConnectAsync().ConfigureAwait(false))
            {
                return settings with { IsPrivate = await ConfirmAsync("Refuse connections from every other network?", isDefault: true).ConfigureAwait(false) };
            }
        }
        catch (IOException exception)
        {
            await output.WriteLineAsync(exception.Message).ConfigureAwait(false);
        }

        await output.WriteLineAsync("Tailscale is not connected yet. Run agentgrid-node network to try again.").ConfigureAwait(false);
        return settings;
    }

    /// <summary>Asks whether to open the firewall, when it is in the way.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>A task that ends when that is settled.</returns>
    private async Task AskFirewallAsync(NodeSettings settings)
    {
        if (!settings.IsShared || await FirewallCommand.ReadAsync(settings).ConfigureAwait(false) is not { Advice.Length: > 0 } status)
        {
            return;
        }

        await output.WriteLineAsync(status.Advice).ConfigureAwait(false);
        if (status.CanOpen && await ConfirmAsync("Open the firewall?", isDefault: !status.IsPublic).ConfigureAwait(false))
        {
            _ = await FirewallCommand.OpenAsync(settings, settings.Port, status.IsPublic, output).ConfigureAwait(false);
        }
        else if (OperatingSystem.IsLinux() && await ConfirmAsync("Run this command now? It asks for your password.", isDefault: true).ConfigureAwait(false))
        {
            var command = status.Advice[(status.Advice.IndexOf(CommandStart, StringComparison.Ordinal) + CommandStart.Length)..];
            var isDone = await NetworkCommand.RunInTerminalAsync("sh", "-c", command).ConfigureAwait(false);
            await output.WriteLineAsync(isDone ? "The firewall is open for your local network." : "That did not work. Run the command yourself later.").ConfigureAwait(false);
        }
    }

    /// <summary>Asks which agents to use.</summary>
    /// <param name="settings">The settings so far.</param>
    /// <returns>The new settings.</returns>
    private async Task<NodeSettings> AskAgentsAsync(NodeSettings settings)
    {
        await AgentCommand.ListAsync(settings, output).ConfigureAwait(false);
        while (await AskAsync("Install a missing agent (claude, codex, copilot, …; empty for none)", string.Empty).ConfigureAwait(false) is { Length: > 0 } product)
        {
            await InstallAsync(product).ConfigureAwait(false);
        }

        foreach (var agent in SettingsEditor.ListAgents(settings))
        {
            var isEnabled = await ConfirmAsync($"Use {agent.Name}?", !settings.DisabledAgents.Contains(agent.Id)).ConfigureAwait(false);
            settings = SettingsEditor.EnableAgent(settings, agent.Name, isEnabled) ?? settings;
        }

        return settings;
    }

    /// <summary>Installs an agent. The setup goes on when that does not work.</summary>
    /// <param name="product">The product.</param>
    /// <returns>A task that ends with the installation.</returns>
    private async Task InstallAsync(string product)
    {
        try
        {
            _ = await AgentCommand.InstallAsync(product, output).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            await output.WriteLineAsync(exception.Message).ConfigureAwait(false);
        }
    }

    /// <summary>Asks for a new agent.</summary>
    /// <param name="settings">The settings so far.</param>
    /// <returns>The new settings.</returns>
    private async Task<NodeSettings> AddAgentAsync(NodeSettings settings)
    {
        var kind = await AskAsync("Product, such as claude, codex or copilot", "claude").ConfigureAwait(false);
        var name = await AskAsync("Name", string.Empty).ConfigureAwait(false);
        var home = await AskAsync("Settings folder of its own (empty for the usual one)", string.Empty).ConfigureAwait(false);
        try
        {
            settings = await AgentCommand.AddAsync(settings, home.Length > 0 ? new[] { kind, name, $"home={home}" } : [kind, name]).ConfigureAwait(false);
            await output.WriteLineAsync("Sign in to it once in a terminal that uses the same settings folder.").ConfigureAwait(false);
        }
        catch (InvalidOperationException exception)
        {
            await output.WriteLineAsync(exception.Message).ConfigureAwait(false);
        }

        return settings;
    }

    /// <summary>Asks for a text.</summary>
    /// <param name="question">The question.</param>
    /// <param name="current">The answer when nothing is entered.</param>
    /// <returns>The answer.</returns>
    private async Task<string> AskAsync(string question, string current)
    {
        await output.WriteAsync(current.Length > 0 ? $"{question} [{current}]: " : $"{question}: ").ConfigureAwait(false);
        var answer = (await input.ReadLineAsync().ConfigureAwait(false))?.Trim();
        return string.IsNullOrEmpty(answer) ? current : answer;
    }

    /// <summary>Asks for a number.</summary>
    /// <param name="question">The question.</param>
    /// <param name="current">The answer when nothing useful is entered.</param>
    /// <returns>The answer.</returns>
    private async Task<int> AskNumberAsync(string question, int current)
    {
        var answer = await AskAsync(question, current.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        return int.TryParse(answer, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : current;
    }

    /// <summary>Asks a question with yes or no.</summary>
    /// <param name="question">The question.</param>
    /// <param name="isDefault">The answer when nothing is entered.</param>
    /// <returns>Whether the answer is yes.</returns>
    private async Task<bool> ConfirmAsync(string question, bool isDefault)
    {
        var answer = await AskAsync(question, isDefault ? "yes" : "no").ConfigureAwait(false);
        return answer.StartsWith("y", StringComparison.OrdinalIgnoreCase);
    }
}
