// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Adds, removes and turns off the agents of this computer.</summary>
/// <param name="store">The node's folder.</param>
/// <param name="loadRegistry">Loads the public registry of agents.</param>
internal sealed class LocalAgentsViewModel(NodeStore store, Func<CancellationToken, Task<List<RegistryAgent>>> loadRegistry) : ViewModel
{
    /// <summary>Gets the supported products.</summary>
    public static AgentKind[] Kinds { get; } = [.. AgentProducts.Kinds];

    /// <summary>Gets the agents.</summary>
    public ObservableCollection<LocalAgentViewModel> Items { get; } = [];

    /// <summary>Gets the public registry of agents.</summary>
    public RegistryViewModel Registry => field ??= new(this, loadRegistry);

    /// <summary>Gets or sets the product of the new agent.</summary>
    public AgentKind Kind
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            if (!CanCreateProfile)
            {
                CreateProfile = false;
            }

            Raise(nameof(CanCreateProfile));
            Raise(nameof(HasHome));
            Raise(nameof(ProfileHelp));
            Raise(nameof(IsOther));
            Raise(nameof(IsCodex));
            Raise(nameof(IsCopilot));
        }
    } = AgentKind.Claude;

    /// <summary>Gets a value indicating whether the provider accepts a profile folder.</summary>
    public bool HasHome => !CreateProfile && AgentProducts.GetHomeVariable(Kind).Length > 0;

    /// <summary>Gets a value indicating whether AgentGrid can manage a local account.</summary>
    public bool CanCreateProfile => Kind is AgentKind.Codex or AgentKind.Claude;

    /// <summary>Gets or sets a value indicating whether to create a dedicated provider home.</summary>
    public bool CreateProfile
    {
        get;
        set
        {
            if (!Set(ref field, value && CanCreateProfile))
            {
                return;
            }

            Raise(nameof(HasHome));
            Raise(nameof(IsCodex));
            Raise(nameof(ProfileHelp));
        }
    }

    /// <summary>Gets the selected provider’s sign-in instructions.</summary>
    public string ProfileHelp => Kind switch
    {
        _ when CreateProfile => "A new profile starts disabled. Sign in, verify the account and enable it here. "
            + "Select both profiles to allow handoff at a usage limit. Profiles share this computer’s files and network.",
        AgentKind.Codex => "For another account, use a separate settings folder. Set CODEX_HOME to that folder in a new terminal, then run codex login and codex login status.",
        AgentKind.Claude => "For another account, use a separate settings folder. Set CLAUDE_CONFIG_DIR to that folder in a new terminal, then run claude auth login and claude auth status.",
        _ when HasHome => $"For another account, set {AgentProducts.GetHomeVariable(Kind)} to its settings folder in a new terminal before signing in.",
        _ => "This provider has no standard settings folder. For custom environment variables, use agentgrid-node agent add.",
    };

    /// <summary>Gets a value indicating whether the new agent needs arguments, because AgentGrid does not know the product.</summary>
    public bool IsOther => Kind == AgentKind.Other;

    /// <summary>Gets a value indicating whether the new agent can work in an environment of Codex Cloud.</summary>
    public bool IsCodex => !CreateProfile && Kind == AgentKind.Codex;

    /// <summary>Gets a value indicating whether the new agent can be the cloud agent of GitHub.</summary>
    public bool IsCopilot => Kind == AgentKind.Copilot;

    /// <summary>Gets or sets the environment of Codex Cloud for the new agent.</summary>
    public string? Cloud { get; set => Set(ref field, value); }

    /// <summary>Gets or sets a value indicating whether the new agent is the cloud agent of GitHub.</summary>
    public bool IsCloudAgent { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the name of the new agent.</summary>
    public string? Name { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the settings folder of the new agent.</summary>
    public string? Home { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the program of the new agent.</summary>
    public string? Program { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the arguments of the new agent.</summary>
    public string? Arguments { get; set => Set(ref field, value); }

    /// <summary>Gets the label of the freshly created account.</summary>
    public string SetupTitle { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets its local login command until it is enabled or the list changes.</summary>
    public string SetupCommand { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets why the agent could not be added.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Lists the agents.</summary>
    internal void Load()
    {
        var settings = store.LoadSettings();
        SetupCommand = string.Empty;
        Items.Clear();
        foreach (var agent in SettingsEditor.ListAgents(settings))
        {
            var isAdded = Array.Exists(settings.Agents, item => item.Name == agent.Name);
            Items.Add(new(agent, isAdded, !settings.DisabledAgents.Contains(agent.Id), this));
        }
    }

    /// <summary>Adds the new agent.</summary>
    internal void Add()
    {
        SetupCommand = string.Empty;
        List<string> options = [];
        if (HasHome && !string.IsNullOrWhiteSpace(Home))
        {
            options.Add($"home={Home.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(Program))
        {
            options.Add($"path={Program.Trim()}");
        }

        if (IsOther && !string.IsNullOrWhiteSpace(Arguments))
        {
            options.Add($"args={Arguments.Trim()}");
        }

        AddCloud(options);
        var label = Name?.Trim() ?? string.Empty;
        if (!Save(settings => CreateProfile
            ? AccountProfiles.Create(store, settings, Kind, label, Program?.Trim())
            : SettingsEditor.AddAgent(settings, Kind, label, [.. options])))
        {
            return;
        }

        if (CreateProfile)
        {
            SetupTitle = $"{label} created · Sign in to enable";
            SetupCommand = Items[^1].SignIn;
        }

        (Name, Home, Program, Arguments, Cloud, IsCloudAgent) = (string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, false);
    }

    /// <summary>Adds an agent of the registry.</summary>
    /// <param name="agent">The agent.</param>
    internal void Add(RegistryAgent agent) => _ = Save(settings => SettingsEditor.AddAgent(settings, agent, agent.Name));

    /// <summary>Turns an agent on or off.</summary>
    /// <param name="name">The agent.</param>
    /// <param name="isEnabled">Whether the grid may use it.</param>
    internal void Enable(string name, bool isEnabled)
    {
        if (SettingsEditor.EnableAgent(store.LoadSettings(), name, isEnabled) is not { } settings)
        {
            return;
        }

        store.SaveSettings(settings);
        SetupCommand = string.Empty;
    }

    /// <summary>Removes an agent that was added by hand.</summary>
    /// <param name="name">The agent.</param>
    internal void Remove(string name)
    {
        if (SettingsEditor.RemoveAgent(store.LoadSettings(), name) is not { } settings)
        {
            return;
        }

        store.SaveSettings(settings);
        Load();
    }

    /// <summary>Adds where the new agent works.</summary>
    /// <param name="options">The options.</param>
    private void AddCloud(List<string> options)
    {
        if (IsCopilot && IsCloudAgent)
        {
            options.Add("cloud=github");
        }
        else if (IsCodex && !string.IsNullOrWhiteSpace(Cloud))
        {
            options.Add($"cloud={Cloud.Trim()}");
        }
    }

    /// <summary>Changes the settings and lists the agents again.</summary>
    /// <param name="change">Makes the new settings.</param>
    /// <returns>Whether it worked.</returns>
    private bool Save(Func<NodeSettings, NodeSettings> change)
    {
        try
        {
            store.SaveSettings(change(store.LoadSettings()));
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Message = exception.Message;
            return false;
        }

        Message = string.Empty;
        Load();
        return true;
    }
}
