// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using System.Text;

namespace AgentGrid.App.Views;

/// <summary>Extracts bounded inert reading text; this is deliberately not an HTML browser or DOM.</summary>
/// <param name="source">The size-checked local HTML buffer.</param>
internal sealed class HtmlReadingText(string source)
{
    /// <summary>The maximum displayed text length before an explicit truncation notice.</summary>
    private const int MaximumCharacters = 256 * 1024;

    /// <summary>The maximum markup tokens inspected for one preview.</summary>
    private const int MaximumTags = 10_000;

    /// <summary>The maximum element name inspected.</summary>
    private const int MaximumName = 64;

    /// <summary>The maximum nesting of excluded active elements.</summary>
    private const int MaximumHiddenDepth = 64;

    /// <summary>Elements whose entire content must be excluded.</summary>
    private static readonly HashSet<string> _excluded =
    [
        "head", "script", "style", "iframe", "object", "applet", "svg", "math", "template", "noscript",
        "form", "textarea", "select", "button", "video", "audio", "canvas",
    ];

    /// <summary>Elements given native text line boundaries.</summary>
    private static readonly HashSet<string> _blocks =
    [
        "p", "div", "section", "article", "header", "footer", "main", "aside", "blockquote", "pre", "ul", "ol",
        "table", "tr", "dl", "dt", "dd", "h1", "h2", "h3", "h4", "h5", "h6", "br", "hr",
    ];

    /// <summary>The sole output buffer, never interpreted as markup.</summary>
    private readonly StringBuilder _output = new();

    /// <summary>The excluded elements currently hiding their bodies.</summary>
    private readonly Stack<string> _hidden = new();

    /// <summary>The next source character.</summary>
    private int _position;

    /// <summary>The number of inspected tags.</summary>
    private int _tags;

    /// <summary>Whether the current block preserves spaces.</summary>
    private bool _preformatted;

    /// <summary>Whether a collapsed text space is pending.</summary>
    private bool _space;

    /// <summary>Extracts inert text from a size-checked local document.</summary>
    /// <param name="text">The source HTML.</param>
    /// <returns>Bounded selectable reading text.</returns>
    internal static string Read(string text)
    {
        var reader = new HtmlReadingText(text);
        return reader.Read();
    }

    /// <summary>Accepts only a bounded portable HTML element name.</summary>
    /// <param name="character">The inspected character.</param>
    /// <returns>Whether the character belongs to an element name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsName(char character) => char.IsAsciiLetterOrDigit(character) || character is '-' or ':';

    /// <summary>Walks source text and markup once without building an unbounded DOM.</summary>
    /// <returns>The visible text and an explicit limit notice when appropriate.</returns>
    private string Read()
    {
        while (_position < source.Length && _output.Length < MaximumCharacters && _tags < MaximumTags)
        {
            if (source[_position] == '<')
            {
                ReadMarkup();
            }
            else
            {
                ReadText();
            }
        }

        if (_position < source.Length)
        {
            _ = _output.Append("\n[HTML preview truncated.]");
        }

        return _output.ToString().Trim('\r', '\n');
    }

    /// <summary>Discards comments, declarations, attributes and malformed tag remainders.</summary>
    private void ReadMarkup()
    {
        _tags++;
        if (source.AsSpan(_position).StartsWith("<!--", StringComparison.Ordinal))
        {
            var endComment = source.IndexOf("-->", _position, StringComparison.Ordinal);
            _position = endComment < 0 ? source.Length : endComment + "-->".Length;
            return;
        }

        var start = _position + 1;
        var closing = start < source.Length && source[start] == '/';
        start += closing ? 1 : 0;
        var end = TagEnd(_position);
        if (end < 0)
        {
            _position = source.Length;
            return;
        }

        var nameEnd = start;
        while (nameEnd < end && IsName(source[nameEnd]))
        {
            nameEnd++;
        }

        var name = nameEnd - start <= MaximumName ? source[start..nameEnd].ToLowerInvariant() : string.Empty;
        _position = end + 1;
        HandleTag(name, closing);
    }

    /// <summary>Finds a tag boundary while treating quoted attribute values as opaque.</summary>
    /// <param name="start">The opening bracket position.</param>
    /// <returns>The closing bracket or minus one for an incomplete tag.</returns>
    private int TagEnd(int start)
    {
        var quote = '\0';
        for (var index = start + 1; index < source.Length; index++)
        {
            var character = source[index];
            if (quote != '\0')
            {
                quote = character == quote ? '\0' : quote;
                continue;
            }

            if (character is '\'' or '"')
            {
                quote = character;
            }
            else if (character == '>')
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>Applies only text boundaries and suppression; no source attribute is retained.</summary>
    /// <param name="name">The normalized element name.</param>
    /// <param name="closing">Whether the tag closes an element.</param>
    private void HandleTag(string name, bool closing)
    {
        if (_hidden.Count > 0)
        {
            UpdateHidden(name, closing);
            return;
        }

        if (_excluded.Contains(name))
        {
            if (!closing)
            {
                _hidden.Push(name);
            }

            return;
        }

        if (name == "pre")
        {
            _preformatted = !closing;
        }

        AddBoundary(name, closing);
    }

    /// <summary>Retains suppression until the matching outer excluded element closes.</summary>
    /// <param name="name">The inspected element.</param>
    /// <param name="closing">Whether this is its closing tag.</param>
    private void UpdateHidden(string name, bool closing)
    {
        if (closing)
        {
            if (name == _hidden.Peek())
            {
                _ = _hidden.Pop();
            }

            return;
        }

        if (!_excluded.Contains(name))
        {
            return;
        }

        if (_hidden.Count == MaximumHiddenDepth)
        {
            _position = source.Length;
            return;
        }

        _hidden.Push(name);
    }

    /// <summary>Adds plain paragraph, list and table separators.</summary>
    /// <param name="name">The normalized tag name.</param>
    /// <param name="closing">Whether this is an ending tag.</param>
    private void AddBoundary(string name, bool closing)
    {
        if (_blocks.Contains(name) || name == "li")
        {
            if (_output.Length > 0 && _output[^1] != '\n')
            {
                _ = _output.Append('\n');
            }

            _space = false;
        }

        if (name == "li" && !closing)
        {
            _ = _output.Append("• ");
        }
        else if (name is "td" or "th")
        {
            _space = true;
        }
    }

    /// <summary>Decodes character entities only into native text, never back into the markup tokenizer.</summary>
    private void ReadText()
    {
        var end = source.IndexOf('<', _position);
        end = end < 0 ? source.Length : end;
        if (_hidden.Count == 0)
        {
            var text = WebUtility.HtmlDecode(source[_position..end]);
            foreach (var character in text)
            {
                if (_output.Length >= MaximumCharacters)
                {
                    return;
                }

                AppendText(character);
            }
        }

        _position = end;
    }

    /// <summary>Retains readable characters and collapses ordinary HTML whitespace.</summary>
    /// <param name="character">One decoded visible character.</param>
    private void AppendText(char character)
    {
        if (char.IsControl(character) && character is not ('\n' or '\r' or '\t'))
        {
            return;
        }

        if (!_preformatted && char.IsWhiteSpace(character))
        {
            _space = true;
            return;
        }

        if (_space && _output.Length > 0 && _output[^1] != '\n')
        {
            _ = _output.Append(' ');
        }

        _space = false;
        _ = _output.Append(character);
    }
}
