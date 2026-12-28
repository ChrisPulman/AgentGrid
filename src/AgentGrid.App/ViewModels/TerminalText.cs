// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;

namespace AgentGrid.App.ViewModels;

/// <summary>Removes ANSI presentation and hyperlink controls across output chunks.</summary>
internal sealed class TerminalText
{
    /// <summary>The current parser state.</summary>
    private EscapeState _state;

    /// <summary>The bounded control parser states.</summary>
    private enum EscapeState
    {
        /// <summary>Visible text.</summary>
        None = 0,

        /// <summary>An escape introducer.</summary>
        Start = 1,

        /// <summary>A control sequence.</summary>
        Csi = 2,

        /// <summary>An operating system command.</summary>
        Osc = 3,

        /// <summary>A possible string terminator.</summary>
        OscEnd = 4,
    }

    /// <summary>Appends only readable text from one output chunk.</summary>
    /// <param name="text">The raw output.</param>
    /// <returns>The visible output.</returns>
    internal string Append(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (_state != EscapeState.None)
            {
                Consume(character);
            }
            else if (character == '\u001b')
            {
                _state = EscapeState.Start;
            }
            else if (!char.IsControl(character) || character is '\n' or '\t')
            {
                _ = result.Append(character);
            }
        }

        return result.ToString();
    }

    /// <summary>Resets control parsing before a new shell starts.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Reset() => _state = EscapeState.None;

    /// <summary>Advances a pending terminal control sequence.</summary>
    /// <param name="character">The next character.</param>
    private void Consume(char character) => _state = _state switch
        {
            EscapeState.Start => character switch { '[' => EscapeState.Csi, ']' => EscapeState.Osc, _ => EscapeState.None },
            EscapeState.Csi => character is >= '@' and <= '~' ? EscapeState.None : EscapeState.Csi,
            EscapeState.Osc => character switch { '\a' => EscapeState.None, '\u001b' => EscapeState.OscEnd, _ => EscapeState.Osc },
            EscapeState.OscEnd => character == '\\' ? EscapeState.None : EscapeState.Osc,
            _ => EscapeState.None,
        };
}
