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

    /// <summary>Spacing implied by cursor motion before the next printable character.</summary>
    private char _separator;

    /// <summary>The last visible character, including across output chunks.</summary>
    private char _last;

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
                AppendVisible(result, character);
            }
            else if (character == '\r')
            {
                _separator = '\n';
            }
        }

        return result.ToString();
    }

    /// <summary>Resets control parsing before a new shell starts.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Reset()
    {
        _state = EscapeState.None;
        _separator = default;
        _last = default;
    }

    /// <summary>Preserves word and line boundaries without expanding arbitrary cursor distances.</summary>
    /// <param name="result">Current output chunk.</param>
    /// <param name="character">Next visible character.</param>
    private void AppendVisible(StringBuilder result, char character)
    {
        if (_separator != default && _last != default && _last != '\n' && character != '\n'
            && (_separator == '\n' || (!char.IsWhiteSpace(_last) && !char.IsWhiteSpace(character))))
        {
            _ = result.Append(_separator);
        }

        _separator = default;
        _last = character;
        _ = result.Append(character);
    }

    /// <summary>Translates cursor moves into plain text separators and discards presentation codes.</summary>
    /// <param name="character">A control sequence character.</param>
    /// <returns>The next parser state.</returns>
    private EscapeState ConsumeCsi(char character)
    {
        _separator = character switch
        {
            _ when "ABEFHfd".Contains(character, StringComparison.Ordinal) => '\n',
            'C' or 'G' when _separator != '\n' => ' ',
            _ => _separator,
        };
        return character is >= '@' and <= '~' ? EscapeState.None : EscapeState.Csi;
    }

    /// <summary>Advances a pending terminal control sequence.</summary>
    /// <param name="character">The next character.</param>
    private void Consume(char character) => _state = _state switch
        {
            EscapeState.Start => character switch { '[' => EscapeState.Csi, ']' => EscapeState.Osc, _ => EscapeState.None },
            EscapeState.Csi => ConsumeCsi(character),
            EscapeState.Osc => character switch { '\a' => EscapeState.None, '\u001b' => EscapeState.OscEnd, _ => EscapeState.Osc },
            EscapeState.OscEnd => character == '\\' ? EscapeState.None : EscapeState.Osc,
            _ => EscapeState.None,
        };
}
