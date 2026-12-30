// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Input;

namespace AgentGrid.App.Services;

/// <summary>Protects typing, assistive navigation, editing and system gestures.</summary>
internal static class ShortcutReserved
{
    /// <summary>Keys that only change modifier state.</summary>
    private static readonly HashSet<Key> _modifierKeys = [Key.LeftCtrl, Key.RightCtrl, Key.LeftAlt, Key.RightAlt, Key.LeftShift, Key.RightShift, Key.LWin, Key.RWin];

    /// <summary>Clipboard, selection, undo and navigation keys owned by editors.</summary>
    private static readonly HashSet<Key> _editingKeys =
    [
        Key.A, Key.C, Key.X, Key.V, Key.Z, Key.Y, Key.Insert, Key.Delete, Key.Back,
        Key.Left, Key.Right, Key.Up, Key.Down, Key.Home, Key.End, Key.Enter,
    ];

    /// <summary>Word navigation and deletion keys owned by editors.</summary>
    private static readonly HashSet<Key> _wordKeys = [Key.Left, Key.Right, Key.Up, Key.Down, Key.Back, Key.Delete];

    /// <summary>Standard macOS application management keys.</summary>
    private static readonly HashSet<Key> _macApplicationKeys = [Key.Q, Key.W, Key.H, Key.M];

    /// <summary>Standard macOS control text editing keys.</summary>
    private static readonly HashSet<Key> _macControlKeys = [Key.D, Key.H, Key.K, Key.O, Key.T];

    /// <summary>Determines whether a parsed gesture must remain available to its owner.</summary>
    /// <param name="gesture">The candidate gesture.</param>
    /// <returns>Whether the gesture is reserved.</returns>
    internal static bool Contains(KeyGesture gesture)
    {
        var modifiers = gesture.KeyModifiers;
        var key = gesture.Key;
        return modifiers is KeyModifiers.None or KeyModifiers.Shift
            ? key is not (>= Key.F1 and <= Key.F24)
            : _modifierKeys.Contains(key) || ComposerGesture(key, modifiers) || SystemGesture(key, modifiers) || EditingGesture(key, modifiers);
    }

    /// <summary>Global commands run before the composer can handle Dictate, references and options.</summary>
    /// <param name="key">The candidate key.</param>
    /// <param name="modifiers">The candidate modifiers.</param>
    /// <returns>Whether the composer owns the gesture.</returns>
    private static bool ComposerGesture(Key key, KeyModifiers modifiers) =>
        key is Key.D or Key.F or Key.O && modifiers is (KeyModifiers.Control | KeyModifiers.Shift) or (KeyModifiers.Meta | KeyModifiers.Shift);

    /// <summary>Protects system, window management and speech input gestures.</summary>
    /// <param name="key">The candidate key.</param>
    /// <param name="modifiers">The candidate modifiers.</param>
    /// <returns>Whether the system owns the gesture.</returns>
    private static bool SystemGesture(Key key, KeyModifiers modifiers)
    {
        if ((modifiers & KeyModifiers.Meta) != 0 && !OperatingSystem.IsMacOS())
        {
            return true;
        }

        if (key is Key.Tab or Key.Escape or Key.Space)
        {
            return true;
        }

        return WindowGesture(key, modifiers) || MacSystemGesture(key, modifiers);
    }

    /// <summary>Protects window closing and system session gestures.</summary>
    /// <param name="key">The candidate key.</param>
    /// <param name="modifiers">The candidate modifiers.</param>
    /// <returns>Whether the desktop owns the gesture.</returns>
    private static bool WindowGesture(Key key, KeyModifiers modifiers) =>
        ((modifiers & KeyModifiers.Alt) != 0 && key is Key.F4 or Key.F10)
        || ((modifiers & KeyModifiers.Control) != 0 && (modifiers & KeyModifiers.Alt) != 0 && key is Key.Delete or Key.Back);

    /// <summary>Protects standard macOS application and dictation combinations.</summary>
    /// <param name="key">The candidate key.</param>
    /// <param name="modifiers">The candidate modifiers.</param>
    /// <returns>Whether macOS owns the gesture.</returns>
    private static bool MacSystemGesture(Key key, KeyModifiers modifiers) =>
        OperatingSystem.IsMacOS()
        && (((modifiers & KeyModifiers.Meta) != 0 && _macApplicationKeys.Contains(key))
            || ((modifiers & KeyModifiers.Control) != 0 && _macControlKeys.Contains(key)));

    /// <summary>Protects selection, clipboard, undo and text navigation.</summary>
    /// <param name="key">The candidate key.</param>
    /// <param name="modifiers">The candidate modifiers.</param>
    /// <returns>Whether an editor owns the gesture.</returns>
    private static bool EditingGesture(Key key, KeyModifiers modifiers)
    {
        var primary = modifiers & ~KeyModifiers.Shift;
        return (primary is KeyModifiers.Control or KeyModifiers.Meta && _editingKeys.Contains(key))
            || (primary == KeyModifiers.Alt && _wordKeys.Contains(key));
    }
}
