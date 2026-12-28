// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Accounts;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Edits named account choices and arms a single manually sent turn.</summary>
internal sealed partial class AccountWindow : Window
{
    /// <summary>The owner of saved presets and the next-turn preference.</summary>
    private readonly MainViewModel _main;

    /// <summary>The installations available when this dialog was opened.</summary>
    private readonly NodeViewModel[] _nodes;

    /// <summary>The presets currently displayed.</summary>
    private AccountPreset[] _presets = [];

    /// <summary>Initializes a new instance of the <see cref="AccountWindow"/> class.</summary>
    /// <param name="main">The account selection owner.</param>
    internal AccountWindow(MainViewModel main)
    {
        _main = main;
        _nodes = main.AccountChoices;
        InitializeComponent();
        CurrentOwner.Text = main.AccountOwner;
        Accounts.ItemsSource = Array.ConvertAll(_nodes, static node => $"{node.HostName} · {node.Name}");
        RefreshPresets();
        Load(main.NextAccount);
    }

    /// <summary>Gets the installation selected in the editor.</summary>
    private NodeViewModel? SelectedNode => Accounts.SelectedIndex >= 0 ? _nodes[Accounts.SelectedIndex] : null;

    /// <summary>Gets the saved preset selected in the list.</summary>
    private AccountPreset? SelectedPreset => Presets.SelectedIndex >= 0 ? _presets[Presets.SelectedIndex] : null;

    /// <summary>Loads a saved preset without arming it.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">The selection event.</param>
    internal void PresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SelectedPreset is { } preset)
        {
            Load(preset);
        }

        DeleteButton.IsEnabled = SelectedPreset is not null;
    }

    /// <summary>Refreshes provider-specific options without changing node settings.</summary>
    /// <param name="sender">The account selector.</param>
    /// <param name="e">The selection event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void AccountChanged(object? sender, SelectionChangedEventArgs e) => UpdateAccount();

    /// <summary>Rebuilds effort choices for the selected model.</summary>
    /// <param name="sender">The model selector.</param>
    /// <param name="e">The selection event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ModelChanged(object? sender, SelectionChangedEventArgs e) => UpdateEfforts();

    /// <summary>Starts editing a new preset with provider defaults.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    internal void NewPreset(object? sender, RoutedEventArgs e)
    {
        Presets.SelectedIndex = -1;
        Load(null);
    }

    /// <summary>Saves the editor values after validation.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    internal void SavePreset(object? sender, RoutedEventArgs e)
    {
        if (ReadEditor() is not { } preset)
        {
            return;
        }

        Status.Text = _main.SaveAccount(preset);
        if (Status.Text.Length > 0)
        {
            return;
        }

        RefreshPresets();
        Presets.SelectedIndex = Array.FindIndex(_presets, item => item.Label == preset.Label);
        Status.Text = "Preset saved. Choose Use for next turn to apply it once.";
    }

    /// <summary>Removes the selected saved configuration.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    internal void RemovePreset(object? sender, RoutedEventArgs e)
    {
        if (SelectedPreset is not { } preset)
        {
            return;
        }

        Status.Text = _main.RemoveAccount(preset);
        RefreshPresets();
    }

    /// <summary>Arms the current editor values for one manually sent turn.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    internal void UseAccount(object? sender, RoutedEventArgs e)
    {
        if (ReadEditor() is not { } preset)
        {
            return;
        }

        Status.Text = _main.SetAccount(preset);
        if (Status.Text.Length == 0)
        {
            Close();
        }
    }

    /// <summary>Clears the one-use preference without deleting saved presets.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    internal void ClearSelection(object? sender, RoutedEventArgs e)
    {
        Status.Text = _main.SetAccount(null);
        CurrentOwner.Text = _main.AccountOwner;
        if (Status.Text.Length == 0)
        {
            Status.Text = "Next selection cleared. Normal account routing will be used.";
        }
    }

    /// <summary>Closes the editor.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">The click.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Dismiss(object? sender, RoutedEventArgs e) => Close();

    /// <summary>Refreshes account details and dependent selectors.</summary>
    private void UpdateAccount()
    {
        var node = SelectedNode;
        Ownership.Text = node is null ? "No authorized orchestrator account is available. Connect and authorize an account first." : AccountPresets.Describe(node);
        Models.ItemsSource = NodeChoices.ListModels(node?.Agent.Models ?? [], string.Empty);
        Models.SelectedIndex = node is null ? -1 : 0;
        SaveButton.IsEnabled = node is not null;
        UseButton.IsEnabled = node is not null;
        UpdateEfforts();
    }

    /// <summary>Lists only the effort options advertised for this model.</summary>
    private void UpdateEfforts()
    {
        var value = (Models.SelectedItem as Choice)?.Value ?? string.Empty;
        var model = NodeChoices.Find(SelectedNode?.Agent.Models ?? [], value);
        Efforts.ItemsSource = NodeChoices.ListEfforts(model, string.Empty);
        Efforts.SelectedIndex = 0;
    }

    /// <summary>Updates saved names without exposing internal account identifiers.</summary>
    private void RefreshPresets()
    {
        Presets.SelectedIndex = -1;
        _presets = _main.AccountOptions;
        Presets.ItemsSource = Array.ConvertAll(_presets, static preset => preset.Label);
        DeleteButton.IsEnabled = false;
    }

    /// <summary>Loads editor values and preserves unsupported saved options for visible validation.</summary>
    /// <param name="preset">The saved configuration or null for defaults.</param>
    private void Load(AccountPreset? preset)
    {
        PresetName.Text = preset?.Label ?? "Next turn";
        Accounts.SelectedIndex = Array.FindIndex(_nodes, node => preset is null || (node.HostId == preset.HostId && node.InstallationId == preset.InstallationId));
        UpdateAccount();
        if (preset is not null && SelectedNode is { } node)
        {
            var models = NodeChoices.ListModels(node.Agent.Models, preset.Model);
            Models.ItemsSource = models;
            Models.SelectedIndex = Array.FindIndex(models, item => item.Value == preset.Model);
            var efforts = NodeChoices.ListEfforts(NodeChoices.Find(node.Agent.Models, preset.Model), preset.Effort);
            Efforts.ItemsSource = efforts;
            Efforts.SelectedIndex = Array.FindIndex(efforts, item => item.Value == preset.Effort);
        }

        Status.Text = preset is not null && SelectedNode is null ? "This preset's account is unavailable. Select an authorized account to update it." : string.Empty;
    }

    /// <summary>Reads editor choices without changing the selected node's defaults.</summary>
    /// <returns>The configuration or null when no account was selected.</returns>
    private AccountPreset? ReadEditor()
    {
        if (SelectedNode is not { } node)
        {
            Status.Text = "Select an authorized account first.";
            return null;
        }

        return new(
            PresetName.Text?.Trim() ?? string.Empty,
            node.HostId,
            node.InstallationId,
            (Models.SelectedItem as Choice)?.Value ?? string.Empty,
            (Efforts.SelectedItem as Choice)?.Value ?? string.Empty);
    }
}
