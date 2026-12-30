// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Views;
using Avalonia.Input;

namespace AgentGrid.Tests;

/// <summary>Verifies terminal control keys, application cursor mode, and local input boundaries.</summary>
internal sealed class TerminalKeyboardTests
{
    /// <summary>Unmodified terminal keys produce their standard VT sequences in normal cursor mode.</summary>
    /// <param name="key">The control key.</param>
    /// <param name="expected">The expected VT sequence.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(Key.Enter, "\r")]
    [Arguments(Key.Escape, "\u001b")]
    [Arguments(Key.Back, "\u007f")]
    [Arguments(Key.Tab, "\t")]
    [Arguments(Key.Up, "\u001b[A")]
    [Arguments(Key.Down, "\u001b[B")]
    [Arguments(Key.Right, "\u001b[C")]
    [Arguments(Key.Left, "\u001b[D")]
    [Arguments(Key.Home, "\u001b[H")]
    [Arguments(Key.End, "\u001b[F")]
    [Arguments(Key.Insert, "\u001b[2~")]
    [Arguments(Key.Delete, "\u001b[3~")]
    [Arguments(Key.PageUp, "\u001b[5~")]
    [Arguments(Key.PageDown, "\u001b[6~")]
    [Arguments(Key.F1, "\u001bOP")]
    [Arguments(Key.F2, "\u001bOQ")]
    [Arguments(Key.F3, "\u001bOR")]
    [Arguments(Key.F4, "\u001bOS")]
    [Arguments(Key.F5, "\u001b[15~")]
    [Arguments(Key.F6, "\u001b[17~")]
    [Arguments(Key.F7, "\u001b[18~")]
    [Arguments(Key.F8, "\u001b[19~")]
    [Arguments(Key.F9, "\u001b[20~")]
    [Arguments(Key.F10, "\u001b[21~")]
    [Arguments(Key.F11, "\u001b[23~")]
    [Arguments(Key.F12, "\u001b[24~")]
    internal async Task Translate_NormalControlKey_ReturnsVtSequence(Key key, string expected) =>
        await Assert.That(TerminalKeyboard.Translate(key, KeyModifiers.None, false)).IsEqualTo(expected);

    /// <summary>Application cursor mode uses SS3 for unmodified cursor and home/end keys.</summary>
    /// <param name="key">The cursor key.</param>
    /// <param name="expected">The expected application sequence.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(Key.Up, "\u001bOA")]
    [Arguments(Key.Down, "\u001bOB")]
    [Arguments(Key.Right, "\u001bOC")]
    [Arguments(Key.Left, "\u001bOD")]
    [Arguments(Key.Home, "\u001bOH")]
    [Arguments(Key.End, "\u001bOF")]
    [Arguments(Key.Delete, "\u001b[3~")]
    [Arguments(Key.F1, "\u001bOP")]
    internal async Task Translate_ApplicationCursor_ReturnsApplicationSequence(Key key, string expected) =>
        await Assert.That(TerminalKeyboard.Translate(key, KeyModifiers.None, true)).IsEqualTo(expected);

    /// <summary>Modified navigation encodes every common modifier combination in both cursor modes.</summary>
    /// <param name="modifiers">The active modifier combination.</param>
    /// <param name="expected">The expected modified arrow sequence.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(KeyModifiers.Shift, "\u001b[1;2A")]
    [Arguments(KeyModifiers.Alt, "\u001b[1;3A")]
    [Arguments(KeyModifiers.Shift | KeyModifiers.Alt, "\u001b[1;4A")]
    [Arguments(KeyModifiers.Control, "\u001b[1;5A")]
    [Arguments(KeyModifiers.Control | KeyModifiers.Shift, "\u001b[1;6A")]
    [Arguments(KeyModifiers.Control | KeyModifiers.Alt, "\u001b[1;7A")]
    [Arguments(KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift, "\u001b[1;8A")]
    internal async Task Translate_ModifiedArrow_PreservesModifiers(KeyModifiers modifiers, string expected)
    {
        await Assert.That(TerminalKeyboard.Translate(Key.Up, modifiers, false)).IsEqualTo(expected);
        await Assert.That(TerminalKeyboard.Translate(Key.Up, modifiers, true)).IsEqualTo(expected);
    }

    /// <summary>Modifiers use the correct sequence family for navigation, function, and single character keys.</summary>
    /// <param name="key">The terminal key.</param>
    /// <param name="modifiers">The active modifiers.</param>
    /// <param name="expected">The expected sequence.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(Key.Tab, KeyModifiers.Shift, "\u001b[Z")]
    [Arguments(Key.Tab, KeyModifiers.Control | KeyModifiers.Shift, "\u001b[1;6Z")]
    [Arguments(Key.Tab, KeyModifiers.Alt, "\u001b\t")]
    [Arguments(Key.Tab, KeyModifiers.Alt | KeyModifiers.Shift, "\u001b\u001b[Z")]
    [Arguments(Key.Enter, KeyModifiers.Alt, "\u001b\r")]
    [Arguments(Key.Enter, KeyModifiers.Shift, "\r")]
    [Arguments(Key.Escape, KeyModifiers.Alt, "\u001b\u001b")]
    [Arguments(Key.Back, KeyModifiers.Control, "\b")]
    [Arguments(Key.Back, KeyModifiers.Alt, "\u001b\u007f")]
    [Arguments(Key.Back, KeyModifiers.Control | KeyModifiers.Alt, "\u001b\b")]
    [Arguments(Key.Home, KeyModifiers.Control, "\u001b[1;5H")]
    [Arguments(Key.End, KeyModifiers.Shift, "\u001b[1;2F")]
    [Arguments(Key.Insert, KeyModifiers.Control, "\u001b[2;5~")]
    [Arguments(Key.Delete, KeyModifiers.Alt, "\u001b[3;3~")]
    [Arguments(Key.PageUp, KeyModifiers.Control, "\u001b[5;5~")]
    [Arguments(Key.PageDown, KeyModifiers.Shift, "\u001b[6;2~")]
    [Arguments(Key.F1, KeyModifiers.Shift, "\u001b[1;2P")]
    [Arguments(Key.F4, KeyModifiers.Control, "\u001b[1;5S")]
    [Arguments(Key.F5, KeyModifiers.Alt, "\u001b[15;3~")]
    [Arguments(Key.F12, KeyModifiers.Control | KeyModifiers.Shift, "\u001b[24;6~")]
    internal async Task Translate_ModifiedControlKey_UsesExpectedSequence(Key key, KeyModifiers modifiers, string expected) =>
        await Assert.That(TerminalKeyboard.Translate(key, modifiers, true)).IsEqualTo(expected);

    /// <summary>Control letter chords reach the process, including interrupt, EOF, and suspend.</summary>
    /// <param name="key">The letter key.</param>
    /// <param name="expected">The expected ASCII control character.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(Key.A, "\u0001")]
    [Arguments(Key.B, "\u0002")]
    [Arguments(Key.C, "\u0003")]
    [Arguments(Key.D, "\u0004")]
    [Arguments(Key.E, "\u0005")]
    [Arguments(Key.F, "\u0006")]
    [Arguments(Key.G, "\u0007")]
    [Arguments(Key.H, "\b")]
    [Arguments(Key.I, "\t")]
    [Arguments(Key.J, "\n")]
    [Arguments(Key.K, "\u000b")]
    [Arguments(Key.L, "\f")]
    [Arguments(Key.M, "\r")]
    [Arguments(Key.N, "\u000e")]
    [Arguments(Key.O, "\u000f")]
    [Arguments(Key.P, "\u0010")]
    [Arguments(Key.Q, "\u0011")]
    [Arguments(Key.R, "\u0012")]
    [Arguments(Key.S, "\u0013")]
    [Arguments(Key.T, "\u0014")]
    [Arguments(Key.U, "\u0015")]
    [Arguments(Key.V, "\u0016")]
    [Arguments(Key.W, "\u0017")]
    [Arguments(Key.X, "\u0018")]
    [Arguments(Key.Y, "\u0019")]
    [Arguments(Key.Z, "\u001a")]
    internal async Task Translate_ControlLetter_ReturnsAsciiControl(Key key, string expected) =>
        await Assert.That(TerminalKeyboard.Translate(key, KeyModifiers.Control, false)).IsEqualTo(expected);

    /// <summary>Control punctuation preserves the conventional ASCII control aliases.</summary>
    /// <param name="key">The punctuation or digit key.</param>
    /// <param name="expected">The expected ASCII control character.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(Key.Space, "\0")]
    [Arguments(Key.D2, "\0")]
    [Arguments(Key.D3, "\u001b")]
    [Arguments(Key.OemOpenBrackets, "\u001b")]
    [Arguments(Key.D4, "\u001c")]
    [Arguments(Key.OemPipe, "\u001c")]
    [Arguments(Key.OemBackslash, "\u001c")]
    [Arguments(Key.D5, "\u001d")]
    [Arguments(Key.OemCloseBrackets, "\u001d")]
    [Arguments(Key.D6, "\u001e")]
    [Arguments(Key.D7, "\u001f")]
    [Arguments(Key.OemMinus, "\u001f")]
    [Arguments(Key.OemQuestion, "\u001f")]
    [Arguments(Key.D8, "\u007f")]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal Task Translate_ControlPunctuation_ReturnsAsciiControl(Key key, string expected) =>
        Translate_ControlLetter_ReturnsAsciiControl(key, expected);

    /// <summary>Printable text, AltGr, and local UI gestures never become terminal control input.</summary>
    /// <param name="key">The text or local shortcut key.</param>
    /// <param name="modifiers">The active modifiers.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    [Arguments(Key.A, KeyModifiers.None)]
    [Arguments(Key.A, KeyModifiers.Shift)]
    [Arguments(Key.A, KeyModifiers.Alt)]
    [Arguments(Key.D2, KeyModifiers.None)]
    [Arguments(Key.Space, KeyModifiers.None)]
    [Arguments(Key.OemOpenBrackets, KeyModifiers.None)]
    [Arguments(Key.Q, KeyModifiers.Control | KeyModifiers.Alt)]
    [Arguments(Key.D2, KeyModifiers.Control | KeyModifiers.Alt)]
    [Arguments(Key.OemPipe, KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift)]
    [Arguments(Key.C, KeyModifiers.Control | KeyModifiers.Shift)]
    [Arguments(Key.V, KeyModifiers.Control | KeyModifiers.Shift)]
    [Arguments(Key.T, KeyModifiers.Control | KeyModifiers.Shift)]
    [Arguments(Key.C, KeyModifiers.Meta)]
    [Arguments(Key.Left, KeyModifiers.Meta)]
    [Arguments(Key.D1, KeyModifiers.Control)]
    [Arguments(Key.None, KeyModifiers.None)]
    [Arguments(Key.LeftShift, KeyModifiers.Shift)]
    internal async Task Translate_TextAndLocalCommands_ReturnsEmpty(Key key, KeyModifiers modifiers) =>
        await Assert.That(TerminalKeyboard.Translate(key, modifiers, false)).IsEmpty();

    /// <summary>Shift retains control chords that are not reserved by the terminal UI.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    internal async Task Translate_ShiftedControlChord_PreservesControlCharacter()
    {
        await Assert.That(TerminalKeyboard.Translate(Key.A, KeyModifiers.Control | KeyModifiers.Shift, false)).IsEqualTo("\u0001");
        await Assert.That(TerminalKeyboard.Translate(Key.OemQuestion, KeyModifiers.Control | KeyModifiers.Shift, false)).IsEqualTo("\u007f");
    }
}
