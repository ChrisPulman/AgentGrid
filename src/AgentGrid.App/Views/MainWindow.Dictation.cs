// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Routes dictation to the owning Master's draft, including from dialogs.</summary>
internal sealed partial class MainWindow
{
    /// <summary>Prevents key repeat from immediately stopping a new recording.</summary>
    private int _voiceKeyHeld;

    /// <summary>Installs application-local keyboard handlers only for the lifetime of this Master.</summary>
    private void InitializeVoiceShortcut()
    {
        Opened += (_, _) =>
        {
            var down = KeyDownEvent.AddClassHandler<Window>(OnVoiceKey, RoutingStrategies.Tunnel);
            var up = KeyUpEvent.AddClassHandler<Window>(OnVoiceRelease, RoutingStrategies.Tunnel, handledEventsToo: true);
            Closed += (_, _) =>
            {
                down.Dispose();
                up.Dispose();
            };
        };
        Activated += (_, _) => Interlocked.Exchange(ref _voiceKeyHeld, 0);
    }

    /// <summary>Consumes the shortcut before a focused control can dispatch it.</summary>
    /// <param name="window">Window receiving keyboard input.</param>
    /// <param name="args">Keyboard event.</param>
    private void OnVoiceKey(Window window, KeyEventArgs args)
    {
        if (args.Key is not (Key.D or Key.Escape or Key.F1) || !OwnsVoiceInput(window))
        {
            return;
        }

        if (args.Key != Key.D)
        {
            HandleVoiceNotice(args);
            return;
        }

        if (args.KeyModifiers is not ((KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift)))
        {
            return;
        }

        args.Handled = true;
        if (Interlocked.Exchange(ref _voiceKeyHeld, 1) != 0)
        {
            return;
        }

        Composer.ToggleVoice(window);
    }

    /// <summary>Handles help and dismissal only while a notice is present.</summary>
    /// <param name="args">The keyboard event.</param>
    private void HandleVoiceNotice(KeyEventArgs args)
    {
        if (args.Key == Key.F1)
        {
            args.Handled = FocusSetup(args.KeyModifiers);
        }
        else if (Composer.HasVoicePanel)
        {
            args.Handled = true;
            Composer.DismissVoice();
        }
    }

    /// <summary>Lets the user explicitly focus a setup link without interrupting other shortcuts.</summary>
    /// <param name="modifiers">Modifiers pressed with F1.</param>
    /// <returns>Whether the indicator accepted focus.</returns>
    private bool FocusSetup(KeyModifiers modifiers)
    {
        if (modifiers != KeyModifiers.None || Composer.Indicator is not { IsVisible: true, SetupLink.IsVisible: true } notice)
        {
            return false;
        }

        notice.Activate();
        return notice.SetupLink.Focus(NavigationMethod.Tab);
    }

    /// <summary>Allows a second physical press even when focus moved to another window.</summary>
    /// <param name="window">Window receiving keyboard input.</param>
    /// <param name="args">Released key.</param>
    private void OnVoiceRelease(Window window, KeyEventArgs args)
    {
        if (args.Key == Key.D && OwnsVoiceInput(window))
        {
            _ = Interlocked.Exchange(ref _voiceKeyHeld, 0);
        }
    }

    /// <summary>Separates independent Masters while supporting ownerless application windows.</summary>
    /// <param name="window">Input source.</param>
    /// <returns>Whether this Master owns the source.</returns>
    private bool OwnsVoiceInput(Window window)
    {
        while (window.Owner is Window owner)
        {
            window = owner;
        }

        if (window is MainWindow)
        {
            return ReferenceEquals(window, this);
        }

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var candidate in desktop.Windows)
            {
                if (candidate is MainWindow)
                {
                    return ReferenceEquals(candidate, this);
                }
            }
        }

        return ReferenceEquals(window, Composer.Indicator);
    }
}
