// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Stages shortcut, presentation and environment changes until the user saves them.</summary>
internal sealed partial class PreferencesWindow : Window
{
    /// <summary>Theme options include inheritance separately from following the OS.</summary>
    private static readonly string[] _choices = ["Inherit", "System", "Light", "Dark"];

    /// <summary>One editor per command.</summary>
    private readonly Dictionary<string, TextBox> _fields = [];

    /// <summary>Settings owner.</summary>
    private MainViewModel? _owner;

    /// <summary>Options to preserve when only the visible environment is edited.</summary>
    private DesktopPreferences _draft = new();

    /// <summary>Workspace being edited.</summary>
    private Guid _project;

    /// <summary>Orchestrator being edited.</summary>
    private Guid _host;

    /// <summary>Initializes a new instance of the <see cref="PreferencesWindow"/> class.</summary>
    public PreferencesWindow()
    {
        InitializeComponent();
        ProjectTheme.ItemsSource = _choices;
        HostTheme.ItemsSource = _choices;
        foreach (var command in Enum.GetValues<ShortcutCommand>())
        {
            AddField(command);
        }
    }

    /// <summary>Captures the current environment before the dialog opens.</summary>
    /// <param name="main">Window model.</param>
    internal void Prepare(MainViewModel main)
    {
        _owner = main;
        _project = main.Projects.Selected.Info.Id;
        _host = main.Selected?.HostId ?? Guid.Empty;
        ProjectTheme.IsEnabled = _project != Guid.Empty;
        HostTheme.IsEnabled = _host != Guid.Empty;
        ProjectLabel.Text = ProjectTheme.IsEnabled ? $"Workspace · {main.Projects.Selected.Name}" : "Select a workspace to set its theme";
        HostLabel.Text = HostTheme.IsEnabled ? $"Orchestrator · {main.Selected?.Main.Place}" : "Open a task to set its orchestrator theme";
        LoadDraft(main.Preferences);
        Message.Text = main.PreferencesRecovered ? "Defaults restored after an invalid configuration. Save to keep them." : string.Empty;
    }

    /// <summary>Discards all staged changes.</summary>
    /// <param name="sender">Cancel button.</param>
    /// <param name="args">Click arguments.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnCancel(object? sender, RoutedEventArgs args) => Close();

    /// <summary>Previews clean defaults before saving.</summary>
    /// <param name="sender">Reset button.</param>
    /// <param name="args">Click arguments.</param>
    internal void OnReset(object? sender, RoutedEventArgs args)
    {
        LoadDraft(new());
        Message.Text = "Saving will reset all shortcuts, reading preferences and theme overrides for every workspace and host.";
    }

    /// <summary>Validates the entire map before applying any settings.</summary>
    /// <param name="sender">Save button.</param>
    /// <param name="args">Click arguments.</param>
    internal void OnSave(object? sender, RoutedEventArgs args)
    {
        var bindings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in _fields)
        {
            bindings.Add(field.Key, field.Value.Text?.Trim() ?? string.Empty);
        }

        var error = ShortcutMap.Validate(bindings);
        if (error.Length > 0)
        {
            Pages.SelectedIndex = 0;
            Message.Text = error;
            return;
        }

        var options = _draft with
        {
            Bindings = bindings,
            ReducedMotion = Reduce.IsChecked == true,
            RenderMath = Formulas.IsChecked == true,
            Announcements = Speech.SelectedIndex,
            Projects = Updated(_draft.Projects, _project, ProjectTheme.SelectedIndex),
            Hosts = Updated(_draft.Hosts, _host, HostTheme.SelectedIndex),
        };
        if (_owner?.SavePreferences(options) == true)
        {
            Close();
            return;
        }

        Message.Text = "Check the selected options or reset to defaults.";
    }

    /// <summary>Preserves other environments and removes explicit inheritance entries.</summary>
    /// <param name="source">Existing choices.</param>
    /// <param name="id">Active environment.</param>
    /// <param name="index">Selected theme including inheritance.</param>
    /// <returns>A separate theme map.</returns>
    private static Dictionary<Guid, ThemeChoice> Updated(Dictionary<Guid, ThemeChoice> source, Guid id, int index)
    {
        var updated = new Dictionary<Guid, ThemeChoice>(source);
        if (index > 0 && id != Guid.Empty)
        {
            updated[id] = (ThemeChoice)(index - 1);
        }
        else
        {
            _ = updated.Remove(id);
        }

        return updated;
    }

    /// <summary>Loads a draft without modifying the currently active settings.</summary>
    /// <param name="draft">Saved or reset options.</param>
    private void LoadDraft(DesktopPreferences draft)
    {
        _draft = draft;
        foreach (var field in _fields)
        {
            field.Value.Text = draft.Bindings[field.Key];
        }

        Speech.SelectedIndex = draft.Announcements;
        Reduce.IsChecked = draft.ReducedMotion;
        Formulas.IsChecked = draft.RenderMath;
        ProjectTheme.SelectedIndex = draft.Projects.TryGetValue(_project, out var project) ? (int)project + 1 : 0;
        HostTheme.SelectedIndex = draft.Hosts.TryGetValue(_host, out var host) ? (int)host + 1 : 0;
    }

    /// <summary>Creates a labeled, keyboard-accessible editor for one command.</summary>
    /// <param name="command">Stable shortcut identity.</param>
    private void AddField(ShortcutCommand command)
    {
        const int limit = 100;
        var label = ShortcutMap.Label(command);
        var row = new Grid { ColumnDefinitions = new("*,*") };
        var input = new TextBox { MaxLength = limit };
        AutomationProperties.SetName(input, label);
        Grid.SetColumn(input, 1);
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        row.Children.Add(input);
        Gestures.Children.Add(row);
        _fields.Add(command.ToString(), input);
    }
}
