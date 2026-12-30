// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Avalonia.Input;

namespace AgentGrid.App.Views;

/// <summary>Translates terminal control keys without duplicating text input or consuming local commands.</summary>
internal static class TerminalKeyboard
{
    /// <summary>The xterm Alt modifier contribution.</summary>
    private const int AltModifier = 2;

    /// <summary>The xterm Control modifier contribution.</summary>
    private const int ControlModifier = 4;

    /// <summary>Encodes a control key using the terminal's current cursor mode.</summary>
    /// <param name="key">The logical key pressed.</param>
    /// <param name="modifiers">The active keyboard modifiers.</param>
    /// <param name="applicationCursor">Whether the application requested application cursor sequences.</param>
    /// <returns>The VT sequence, or an empty string for text input, local commands, and unsupported keys.</returns>
    internal static string Translate(Key key, KeyModifiers modifiers, bool applicationCursor)
    {
        if ((modifiers & KeyModifiers.Meta) != 0
            || (modifiers == (KeyModifiers.Control | KeyModifiers.Shift) && key is Key.C or Key.V or Key.T))
        {
            return string.Empty;
        }

        return key switch
        {
            Key.Enter => WithAlt("\r", modifiers),
            Key.Escape => WithAlt("\u001b", modifiers),
            Key.Back => WithAlt((modifiers & KeyModifiers.Control) != 0 ? "\b" : "\u007f", modifiers),
            Key.Tab => TabSequence(modifiers),
            Key.Up => LetterSequence('A', modifiers, applicationCursor),
            Key.Down => LetterSequence('B', modifiers, applicationCursor),
            Key.Right => LetterSequence('C', modifiers, applicationCursor),
            Key.Left => LetterSequence('D', modifiers, applicationCursor),
            Key.Home => LetterSequence('H', modifiers, applicationCursor),
            Key.End => LetterSequence('F', modifiers, applicationCursor),
            Key.Insert => TildeSequence("2", modifiers),
            Key.Delete => TildeSequence("3", modifiers),
            Key.PageUp => TildeSequence("5", modifiers),
            Key.PageDown => TildeSequence("6", modifiers),
            >= Key.F1 and <= Key.F4 => LetterSequence((char)('P' + ((int)key - (int)Key.F1)), modifiers, true),
            >= Key.F5 and <= Key.F12 => FunctionSequence(key, modifiers),
            _ => ControlSequence(key, modifiers)
        };
    }

    /// <summary>Builds a cursor or function key sequence with xterm modifier parameters.</summary>
    /// <param name="final">The final character identifying the key.</param>
    /// <param name="modifiers">The active modifiers.</param>
    /// <param name="application">Whether an unmodified key uses an SS3 prefix.</param>
    /// <returns>The encoded key sequence.</returns>
    private static string LetterSequence(char final, KeyModifiers modifiers, bool application)
    {
        var parameter = ModifierParameter(modifiers);
        if (parameter != '1')
        {
            return $"\u001b[1;{parameter}{final}";
        }

        return application ? $"\u001bO{final}" : $"\u001b[{final}";
    }

    /// <summary>Builds a numbered editing or function key sequence.</summary>
    /// <param name="number">The terminal key number.</param>
    /// <param name="modifiers">The active modifiers.</param>
    /// <returns>The encoded key sequence.</returns>
    private static string TildeSequence(string number, KeyModifiers modifiers)
    {
        var parameter = ModifierParameter(modifiers);
        return parameter == '1' ? $"\u001b[{number}~" : $"\u001b[{number};{parameter}~";
    }

    /// <summary>Maps the remaining standard function keys to their terminal numbers.</summary>
    /// <param name="key">A function key from F5 through F12.</param>
    /// <param name="modifiers">The active modifiers.</param>
    /// <returns>The encoded key sequence.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string FunctionSequence(Key key, KeyModifiers modifiers) => TildeSequence(
        key switch
        {
            Key.F5 => "15",
            Key.F6 => "17",
            Key.F7 => "18",
            Key.F8 => "19",
            Key.F9 => "20",
            Key.F10 => "21",
            Key.F11 => "23",
            _ => "24"
        },
        modifiers);

    /// <summary>Encodes a tab or reverse tab without consuming printable characters.</summary>
    /// <param name="modifiers">The active modifiers.</param>
    /// <returns>The encoded tab sequence.</returns>
    private static string TabSequence(KeyModifiers modifiers)
    {
        if ((modifiers & KeyModifiers.Shift) == 0)
        {
            return WithAlt("\t", modifiers);
        }

        return (modifiers & KeyModifiers.Control) != 0 ? LetterSequence('Z', modifiers, false) : WithAlt("\u001b[Z", modifiers);
    }

    /// <summary>Encodes ASCII control chords while leaving AltGr and printable keys to text input.</summary>
    /// <param name="key">The logical key pressed.</param>
    /// <param name="modifiers">The active modifiers.</param>
    /// <returns>An ASCII control character or an empty string.</returns>
    private static string ControlSequence(Key key, KeyModifiers modifiers)
    {
        if ((modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) != KeyModifiers.Control)
        {
            return string.Empty;
        }

        if (key is >= Key.A and <= Key.Z)
        {
            return ((char)((int)key - (int)Key.A + 1)).ToString();
        }

        return key == Key.OemQuestion && (modifiers & KeyModifiers.Shift) != 0 ? "\u007f" : ControlPunctuation(key);
    }

    /// <summary>Maps punctuation control chords to their ASCII aliases.</summary>
    /// <param name="key">The punctuation or digit key.</param>
    /// <returns>The control character or an empty string for unsupported keys.</returns>
    private static string ControlPunctuation(Key key) => key switch
    {
        Key.Space or Key.D2 => "\0",
        Key.OemOpenBrackets or Key.D3 => "\u001b",
        Key.OemPipe or Key.OemBackslash or Key.D4 => "\u001c",
        Key.OemCloseBrackets or Key.D5 => "\u001d",
        Key.D6 => "\u001e",
        Key.OemMinus or Key.OemQuestion or Key.D7 => "\u001f",
        Key.D8 => "\u007f",
        _ => string.Empty
    };

    /// <summary>Calculates the single digit xterm modifier parameter.</summary>
    /// <param name="modifiers">The active modifiers.</param>
    /// <returns>One plus the Shift, Alt, and Control modifier bit values.</returns>
    private static char ModifierParameter(KeyModifiers modifiers) => (char)('1'
        + ((modifiers & KeyModifiers.Shift) != 0 ? 1 : 0)
        + ((modifiers & KeyModifiers.Alt) != 0 ? AltModifier : 0)
        + ((modifiers & KeyModifiers.Control) != 0 ? ControlModifier : 0));

    /// <summary>Prefixes single character keys with Escape when Alt is held.</summary>
    /// <param name="sequence">The unmodified key sequence.</param>
    /// <param name="modifiers">The active modifiers.</param>
    /// <returns>The key sequence with its optional Alt prefix.</returns>
    private static string WithAlt(string sequence, KeyModifiers modifiers) => (modifiers & KeyModifiers.Alt) != 0 ? $"\u001b{sequence}" : sequence;
}
