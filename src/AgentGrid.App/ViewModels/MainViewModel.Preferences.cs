// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Applies validated desktop preferences to the current workspace.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Gets the active keyboard and accessibility configuration.</summary>
    public DesktopPreferences Preferences { get; private set; } = new();

    /// <summary>Gets a value indicating whether the saved options were invalid.</summary>
    public bool PreferencesRecovered { get; private set; }

    /// <summary>Gets the settings shortcut shown in both sidebar layouts.</summary>
    public string SettingsHint => Hint(ShortcutCommand.Preferences, "Settings");

    /// <summary>Gets the current workspace search hint.</summary>
    public string SearchHint => Hint(ShortcutCommand.QuickOpen, "Search files, tabs, URLs and workspaces");

    /// <summary>Persists a reviewed configuration as one update and notifies the active window.</summary>
    /// <param name="options">The candidate desktop preferences.</param>
    /// <returns>Whether the new configuration was accepted.</returns>
    internal bool SavePreferences(DesktopPreferences options)
    {
        var section = JsonSerializer.SerializeToElement(options, MasterJsonContext.Default.DesktopPreferences);
        var snapshot = DesktopPreferences.Read(section, out var invalid);
        if (invalid)
        {
            return false;
        }

        Change(known => known with { Desktop = section });
        Preferences = snapshot;
        PreferencesRecovered = false;
        ApplyEnvironmentTheme();
        Raise(nameof(Preferences));
        Raise(nameof(PreferencesRecovered));
        Raise(nameof(SettingsHint));
        Raise(nameof(SearchHint));
        return true;
    }

    /// <summary>Initializes shortcuts and the active environment after project restoration.</summary>
    private void InitializePreferences()
    {
        Preferences = DesktopPreferences.Read(_settings.Desktop, out var recovered);
        PreferencesRecovered = recovered;
        Projects.PropertyChanged += OnWorkspaceChanged;
        ApplyEnvironmentTheme();
    }

    /// <summary>Applies the most specific active override without changing the desktop default.</summary>
    private void ApplyEnvironmentTheme()
    {
        var theme = Preferences.Resolve(Projects.Selected.Info.Id, Selected?.HostId ?? Guid.Empty, _settings.Theme);
        if (theme != _themes.Choice)
        {
            _themes.Choose(theme);
        }
    }

    /// <summary>Formats only currently bound gestures.</summary>
    /// <param name="command">The command.</param>
    /// <param name="label">The visible description.</param>
    /// <returns>The current hint.</returns>
    private string Hint(ShortcutCommand command, string label)
    {
        var gesture = Preferences.Bindings[command.ToString()];
        return gesture.Length == 0 ? label : $"{label}  ·  {gesture}";
    }
}
