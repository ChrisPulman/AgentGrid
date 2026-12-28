// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Parses a small offline LaTeX subset without execution or reflection.</summary>
internal sealed class MathParser
{
    /// <summary>The longest supported expression.</summary>
    internal const int MaximumLength = 4096;

    /// <summary>The maximum group nesting.</summary>
    private const int MaximumDepth = 24;

    /// <summary>The input.</summary>
    private readonly string _source;

    /// <summary>The current character.</summary>
    private int _position;

    /// <summary>The remaining atom budget.</summary>
    private int _remaining = 1024;

    /// <summary>Whether the expression is valid.</summary>
    private bool _valid = true;

    /// <summary>Initializes a new instance of the <see cref="MathParser"/> class.</summary>
    /// <param name="source">The expression.</param>
    private MathParser(string source) => _source = source;

    /// <summary>Parses an expression, rejecting unsupported or malformed input in its entirety.</summary>
    /// <param name="source">The expression without delimiters.</param>
    /// <returns>The layout tree, or null for raw fallback.</returns>
    internal static MathNode? Parse(string source)
    {
        if (string.IsNullOrWhiteSpace(source) || source.Length > MaximumLength)
        {
            return null;
        }

        var parser = new MathParser(source);
        var result = parser.ReadRow(0, grouped: false);
        return parser._valid && parser._position == source.Length ? result : null;
    }

    /// <summary>Creates a glyph atom.</summary>
    /// <param name="text">The glyphs.</param>
    /// <returns>The atom.</returns>
    private static MathNode Literal(string text) => new(MathKind.Text, text, []);

    /// <summary>Checks unsupported structural characters.</summary>
    /// <param name="character">The character.</param>
    /// <returns>Whether it is a literal.</returns>
    private static bool IsLiteral(char character) => "}^_$&#".IndexOf(character, StringComparison.Ordinal) < 0;

    /// <summary>Reads a group of atoms.</summary>
    /// <param name="depth">The nesting depth.</param>
    /// <param name="grouped">Whether a closing brace is required.</param>
    /// <returns>The group.</returns>
    private MathNode ReadRow(int depth, bool grouped)
    {
        var children = new List<MathNode>();
        while (_valid && _position < _source.Length && _source[_position] != '}')
        {
            var atom = ReadAtom(depth);
            var scripts = 0;
            while (_valid && _position < _source.Length && _source[_position] is '^' or '_')
            {
                scripts++;
                _valid &= scripts <= MaximumDepth;
                var kind = _source[_position] == '^' ? MathKind.Superscript : MathKind.Subscript;
                _position++;
                atom = new(kind, string.Empty, [atom, ReadAtom(depth + 1)]);
            }

            children.Add(atom);
        }

        if (grouped)
        {
            _valid &= _position < _source.Length;
            _position++;
        }

        return new(MathKind.Row, string.Empty, children);
    }

    /// <summary>Reads an atom within fixed depth and work limits.</summary>
    /// <param name="depth">The nesting depth.</param>
    /// <returns>The atom.</returns>
    private MathNode ReadAtom(int depth)
    {
        _remaining--;
        if (depth > MaximumDepth || _remaining < 0 || _position >= _source.Length)
        {
            _valid = false;
            return Literal(string.Empty);
        }

        var character = _source[_position];
        _position++;
        if (character == '{')
        {
            return ReadRow(depth + 1, grouped: true);
        }

        if (character == '\\')
        {
            return ReadCommand(depth);
        }

        _valid &= IsLiteral(character);
        return Literal(character.ToString());
    }

    /// <summary>Reads a supported command.</summary>
    /// <param name="depth">The nesting depth.</param>
    /// <returns>The resulting atom.</returns>
    private MathNode ReadCommand(int depth)
    {
        var start = _position;
        while (_position < _source.Length && char.IsAsciiLetter(_source[_position]))
        {
            _position++;
        }

        var command = _source[start.._position];
        if (command == "frac")
        {
            return new(MathKind.Fraction, string.Empty, [ReadGroup(depth), ReadGroup(depth)]);
        }

        if (command == "sqrt")
        {
            return new(MathKind.Root, string.Empty, [ReadGroup(depth)]);
        }

        var symbol = MathSymbols.Find(command);
        _valid &= symbol is not null;
        return Literal(symbol ?? string.Empty);
    }

    /// <summary>Reads a required brace-delimited operand.</summary>
    /// <param name="depth">The nesting depth.</param>
    /// <returns>The operand.</returns>
    private MathNode ReadGroup(int depth)
    {
        while (_position < _source.Length && char.IsWhiteSpace(_source[_position]))
        {
            _position++;
        }

        if (_position >= _source.Length || _source[_position] != '{')
        {
            _valid = false;
            return Literal(string.Empty);
        }

        return ReadAtom(depth + 1);
    }
}
