// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Adds, removes and turns off the agents of this computer.</summary>
/// <param name="store">The node's folder.</param>
internal sealed class LocalAgentsViewModel(NodeStore store) : ViewModel
{
    /// <summary>Gets the supported products.</summary>
    public static AgentKind[] Kinds { get; } = [AgentKind.Claude, AgentKind.Codex];

    /// <summary>Gets the agents.</summary>
    public ObservableCollection<LocalAgentViewModel> Items { get; } = [];

    /// <summary>Gets or sets the product of the new agent.</summary>
    public AgentKind Kind { get; set => Set(ref field, value); } = AgentKind.Claude;

    /// <summary>Gets or sets the name of the new agent.</summary>
    public string? Name { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the settings folder of the new agent.</summary>
    public string? Home { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the program of the new agent.</summary>
    public string? Program { get; set => Set(ref field, value); }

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
        List<string> options = [];
        if (!string.IsNullOrWhiteSpace(Home))
        {
            options.Add($"home={Home.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(Program))
        {
            options.Add($"path={Program.Trim()}");
        }

        try
        {
            store.SaveSettings(SettingsEditor.AddAgent(store.LoadSettings(), Kind, Name?.Trim() ?? string.Empty, [.. options]));
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IOException)
        {
            Message = exception.Message;
            return;
        }

        (Name, Home, Program, Message) = (string.Empty, string.Empty, string.Empty, string.Empty);
        Load();
    }

    /// <summary>Turns an agent on or off.</summary>
    /// <param name="name">The agent.</param>
    /// <param name="isEnabled">Whether the grid may use it.</param>
    internal void Enable(string name, bool isEnabled)
    {
        if (SettingsEditor.EnableAgent(store.LoadSettings(), name, isEnabled) is { } settings)
        {
            store.SaveSettings(settings);
        }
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
}
