// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Routes configurable commands and restores keyboard position across temporary surfaces.</summary>
internal sealed partial class MainWindow
{
    /// <summary>Keyboard regions in reading order.</summary>
    private static readonly ShortcutCommand[] _regions =
    [
        ShortcutCommand.FocusTasks, ShortcutCommand.FocusThread, ShortcutCommand.FocusComposer,
        ShortcutCommand.FocusDetails, ShortcutCommand.QuickOpen,
    ];

    /// <summary>Precompiled gestures for allocation-free dispatch on the typing path.</summary>
    private Dictionary<(Key Key, KeyModifiers Modifiers), ShortcutCommand> _bindings = [];

    /// <summary>Model whose accessibility preferences are currently observed.</summary>
    private MainViewModel? _navigation;

    /// <summary>Connects the top-level keyboard and environment settings.</summary>
    private void InitializeNavigation()
    {
        DataContextChanged += (_, _) => BindNavigation(DataContext as MainViewModel);
        Closed += (_, _) => BindNavigation(null);
        ObserveOverlay(Settings, Settings.DoneSettings);
        ObserveOverlay(ActivityInbox, ActivityInbox.CloseInbox);
        ObserveOverlay(Confirmation, Confirmation.CloseButton);
    }

    /// <summary>Attaches to the active window model.</summary>
    /// <param name="main">New data context, or null on shutdown.</param>
    private void BindNavigation(MainViewModel? main)
    {
        _navigation?.PropertyChanged -= OnNavigationChanged;
        _navigation = main;
        if (main is null)
        {
            return;
        }

        main.PropertyChanged += OnNavigationChanged;
        ApplyPreferences(main.Preferences);
    }

    /// <summary>Refreshes the current window after a save.</summary>
    /// <param name="sender">The current model.</param>
    /// <param name="args">The changed property.</param>
    private void OnNavigationChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(MainViewModel.Preferences) && sender is MainViewModel main)
        {
            ApplyPreferences(main.Preferences);
        }
    }

    /// <summary>Applies presentation settings immediately.</summary>
    /// <param name="preferences">Validated settings.</param>
    private void ApplyPreferences(DesktopPreferences preferences)
    {
        MotionSettings.Apply(Application.Current!, preferences.ReducedMotion);
        _bindings = ShortcutMap.Compile(preferences.Bindings);
        _ = SetValue(MathView.RenderMathProperty, preferences.RenderMath);
        Conversation.ToolAnnouncements = (ToolAnnouncementMode)preferences.Announcements;
    }

    /// <summary>Restores focus to the invoking control, or a visible fallback if it has gone.</summary>
    /// <param name="overlay">Temporary view.</param>
    /// <param name="first">Safe initial action.</param>
    private void ObserveOverlay(Control overlay, Control first)
    {
        Control? previous = null;
        overlay.PropertyChanged += (_, change) =>
        {
            if (change.Property != IsVisibleProperty || !IsVisible)
            {
                return;
            }

            if (overlay.IsVisible)
            {
                previous = FocusManager?.GetFocusedElement() as Control;
            }

            Dispatcher.UIThread.Post(
                static state =>
                {
                    var (owner, target) = ((MainWindow, Control?))state!;
                    owner.RecoverFocus(target);
                },
                (this, overlay.IsVisible ? first : previous),
                DispatcherPriority.Loaded);
        };
    }

    /// <summary>Restores focus only to a currently available region.</summary>
    /// <param name="target">Preferred focus destination.</param>
    private void RecoverFocus(Control? target)
    {
        if (!IsVisible || Confirmation.IsVisible)
        {
            return;
        }

        if (target is { IsEffectivelyVisible: true } && target.Focus(NavigationMethod.Tab))
        {
            return;
        }

        Control fallback = this switch
        {
            { Settings.IsVisible: true } => Settings.DoneSettings,
            { ActivityInbox.IsVisible: true } => ActivityInbox.CloseInbox,
            _ => Composer.PromptBox,
        };
        _ = fallback.Focus(NavigationMethod.Tab);
    }

    /// <summary>Dispatches a resolved workspace gesture.</summary>
    /// <param name="main">Current workspace.</param>
    /// <param name="command">Mapped action.</param>
    /// <returns>Whether the command was handled.</returns>
    private bool RunShortcut(MainViewModel main, ShortcutCommand command)
    {
        switch (command)
        {
            case ShortcutCommand.Preferences:
                {
                    main.Settings.Open();
                    break;
                }

            case ShortcutCommand.NewTask:
                {
                    main.StartNew();
                    RecoverFocus(Composer.PromptBox);
                    break;
                }

            case ShortcutCommand.TogglePanel:
                {
                    main.Panel.IsPinned = !main.Panel.IsPinned;
                    RecoverFocus(main.Panel.IsOpen ? Wide.Pin : Composer.PromptBox);
                    break;
                }

            case ShortcutCommand.NextRegion or ShortcutCommand.PreviousRegion:
                {
                    CycleRegion(main, command == ShortcutCommand.NextRegion ? 1 : -1);
                    break;
                }

            case ShortcutCommand.FocusLeft or ShortcutCommand.FocusRight or ShortcutCommand.MoveLeft or ShortcutCommand.MoveRight:
                return NavigateBoard(command);
            default:
                return FocusRegion(main, command);
        }

        return true;
    }

    /// <summary>Cycles between available regions, skipping hidden destinations.</summary>
    /// <param name="main">Active model.</param>
    /// <param name="step">Direction of traversal.</param>
    private void CycleRegion(MainViewModel main, int step)
    {
        var current = this switch
        {
            { Wide.IsKeyboardFocusWithin: true } or { Rail.IsKeyboardFocusWithin: true } => ShortcutCommand.FocusTasks,
            { Conversation.IsKeyboardFocusWithin: true } => ShortcutCommand.FocusThread,
            { Composer.IsKeyboardFocusWithin: true } => ShortcutCommand.FocusComposer,
            { Tabs.IsKeyboardFocusWithin: true } or { RightRail.IsKeyboardFocusWithin: true } or { RightPin.IsKeyboardFocusWithin: true } => ShortcutCommand.FocusDetails,
            _ => ShortcutCommand.QuickOpen,
        };
        var index = Array.IndexOf(_regions, current);
        for (var attempt = 0; attempt < _regions.Length; attempt++)
        {
            index = (index + step + _regions.Length) % _regions.Length;
            if (FocusRegion(main, _regions[index]))
            {
                return;
            }
        }
    }

    /// <summary>Focuses an available control in the requested region.</summary>
    /// <param name="main">Active model.</param>
    /// <param name="command">Destination.</param>
    /// <returns>Whether the destination accepted focus.</returns>
    private bool FocusRegion(MainViewModel main, ShortcutCommand command)
    {
        if (command == ShortcutCommand.FocusDetails)
        {
            main.RightPanel.Open();
        }
        else
        {
            main.RightPanel.Fold();
        }

        if (command == ShortcutCommand.FocusTasks)
        {
            main.Panel.Open();
            Dispatcher.UIThread.Post(
                static state =>
                {
                    var owner = (MainWindow)state!;
                    owner.RecoverFocus(owner.Wide.TaskList.FindDescendantOfType<ListBox>() ?? (Control)owner.Wide.OpenProject);
                },
                this,
                DispatcherPriority.Loaded);
            return true;
        }

        main.Panel.Fold();
        Control? target = command switch
        {
            ShortcutCommand.FocusThread => Conversation.TaskLanes,
            ShortcutCommand.FocusComposer => Composer.PromptBox,
            ShortcutCommand.FocusDetails => Tabs.SelectedItem as TabItem,
            ShortcutCommand.QuickOpen => QuickOpen,
            _ => null,
        };
        if (target is not { IsEffectivelyVisible: true } || !target.Focus(NavigationMethod.Tab))
        {
            return false;
        }

        if (ReferenceEquals(target, QuickOpen))
        {
            QuickOpen.SelectAll();
        }

        return true;
    }
}
