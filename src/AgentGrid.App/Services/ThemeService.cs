// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;
using Avalonia.Platform;
using Avalonia.Styling;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.App.Services;

/// <summary>Applies the chosen theme and reports which one is shown, also when the operating system changes it.</summary>
internal sealed class ThemeService : IDisposable
{
    /// <summary>The application.</summary>
    private readonly Application _application;

    /// <summary>Whether the dark theme is shown.</summary>
    private readonly StateSignal<bool> _isDark;

    /// <summary>The operating system's preference.</summary>
    private readonly IPlatformSettings? _platform;

    /// <summary>Initializes a new instance of the <see cref="ThemeService"/> class.</summary>
    /// <param name="application">The application.</param>
    /// <param name="choice">The theme to start with.</param>
    public ThemeService(Application application, ThemeChoice choice)
    {
        _application = application;
        _isDark = new(application.ActualThemeVariant == ThemeVariant.Dark);
        _platform = application.PlatformSettings;
        _platform?.ColorValuesChanged += OnSystemChanged;
        application.ActualThemeVariantChanged += OnThemeChanged;
        Choose(choice);
    }

    /// <summary>Gets whether the dark theme is shown. This is the hook for anything that must follow the theme.</summary>
    public IObservable<bool> IsDark => _isDark;

    /// <summary>Gets the chosen theme.</summary>
    public ThemeChoice Choice { get; private set; }

    /// <inheritdoc/>
    public void Dispose()
    {
        _platform?.ColorValuesChanged -= OnSystemChanged;
        _application.ActualThemeVariantChanged -= OnThemeChanged;
        _isDark.Dispose();
    }

    /// <summary>Chooses a theme.</summary>
    /// <param name="choice">The theme.</param>
    internal void Choose(ThemeChoice choice)
    {
        Choice = choice;
        _application.RequestedThemeVariant = choice switch
        {
            ThemeChoice.Light => ThemeVariant.Light,
            ThemeChoice.Dark => ThemeVariant.Dark,
            _ => GetSystemTheme(),
        };
    }

    /// <summary>Reads the operating system's preference.</summary>
    /// <returns>The theme.</returns>
    private ThemeVariant GetSystemTheme() =>
        _platform?.GetColorValues().ThemeVariant == PlatformThemeVariant.Light ? ThemeVariant.Light : ThemeVariant.Dark;

    /// <summary>Follows the operating system unless a theme was chosen.</summary>
    /// <param name="sender">The operating system.</param>
    /// <param name="values">Its colors.</param>
    private void OnSystemChanged(object? sender, PlatformColorValues values)
    {
        if (Choice == ThemeChoice.System)
        {
            Choose(ThemeChoice.System);
        }
    }

    /// <summary>Reports the theme that is shown now.</summary>
    /// <param name="sender">The application.</param>
    /// <param name="args">Nothing of interest.</param>
    private void OnThemeChanged(object? sender, EventArgs args) => _isDark.Value = _application.ActualThemeVariant == ThemeVariant.Dark;
}
