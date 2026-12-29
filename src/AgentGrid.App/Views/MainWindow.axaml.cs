// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Styling;

namespace AgentGrid.App.Views;

/// <summary>Shows projects and tasks on the left, the selected task in the middle, and the grid or the project on the right.</summary>
internal sealed partial class MainWindow : Window
{
    /// <summary>The icon for the light theme.</summary>
    private readonly WindowIcon _lightIcon = LoadIcon("Light");

    /// <summary>The icon for the dark theme.</summary>
    private readonly WindowIcon _darkIcon = LoadIcon("Dark");

    /// <summary>Initializes a new instance of the <see cref="MainWindow"/> class.</summary>
    public MainWindow()
    {
        InitializeComponent();
        InitializeSidebars();
        InitializeWorkspace();
        InitializeNavigation();
        Closing += (_, _) => Composer.DismissVoice();
        Side.PropertyChanged += (_, change) =>
        {
            if (change.Property == IsVisibleProperty && !Side.IsVisible)
            {
                Composer.DismissVoice();
            }
        };
        ActualThemeVariantChanged += (_, _) => UpdateIcon();
        UpdateIcon();

        // The user may have changed files in another program.
        Activated += OnActivated;
        AddHandler(PointerMovedEvent, OnUsed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, OnUsed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, OnUsed, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnUsed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>Gets how the panel shows: next to the task when it stays open, and over the task otherwise.</summary>
    public static FuncValueConverter<bool, SplitViewDisplayMode> PanelMode { get; } = new(static isPinned => isPinned
        ? SplitViewDisplayMode.CompactInline
        : SplitViewDisplayMode.CompactOverlay);

    /// <summary>Gets what remembers when somebody used the window last.</summary>
    internal Presence? Presence { get; init; }

    /// <summary>Lets the user write another name for a task.</summary>
    /// <param name="thread">The task.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Rename(ThreadViewModel thread) => Wide.Rename(thread);

    /// <summary>Loads a theme-specific icon from the application resources.</summary>
    /// <param name="theme">The icon theme.</param>
    /// <returns>The loaded icon.</returns>
    private static WindowIcon LoadIcon(string theme)
    {
        using var stream = AssetLoader.Open(new($"avares://AgentGrid/Assets/AgentGrid.{theme}.ico"));
        return new(stream);
    }

    /// <summary>Reads the project again.</summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">The event.</param>
    private void OnActivated(object? sender, EventArgs args) => _ = (DataContext as MainViewModel)?.Projects.Selected.RefreshAsync();

    /// <summary>Notes that somebody uses the window.</summary>
    /// <param name="sender">The window.</param>
    /// <param name="args">The event.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnUsed(object? sender, RoutedEventArgs args) => Presence?.Touch();

    /// <summary>Matches the window icon to the current theme.</summary>
    private void UpdateIcon() => Icon = ActualThemeVariant == ThemeVariant.Dark ? _darkIcon : _lightIcon;
}
