// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace AgentGrid.App.Services;

/// <summary>Produces bounded lexical coloring with source-generated, AOT-compatible patterns.</summary>
internal static partial class CodeSyntax
{
    /// <summary>The largest document colored on an editing pass; larger documents retain native plain-text editing.</summary>
    private const int MaximumLength = 200_000;

    /// <summary>The common source extensions for lexical coloring.</summary>
    private static readonly FrozenSet<string> _extensions = new[]
    {
        ".cs", ".csx", ".js", ".jsx", ".ts", ".tsx", ".json", ".jsonc", ".py", ".ps1", ".sh", ".bash", ".zsh",
        ".xml", ".axaml", ".xaml", ".html", ".htm", ".svg", ".css", ".scss", ".yaml", ".yml", ".toml", ".sql",
        ".c", ".h", ".cpp", ".hpp", ".java", ".go", ".rs", ".fs", ".fsx",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>A compact reserved-word vocabulary shared by the supported source formats.</summary>
    private static readonly FrozenSet<string> _keywords = (
        "abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double dynamic else enum event explicit extern "
        + "false finally fixed float for foreach from get global goto if implicit in init int interface internal is let lock long namespace new null object operator out override "
        + "params partial private protected public readonly record ref required return sbyte sealed select set short sizeof stackalloc static string struct switch this throw true try "
        + "typeof uint ulong unchecked unsafe ushort using value var virtual void volatile when where while with yield function export import extends implements package def lambda "
        + "None True False and or not elif except pass raise self print fn impl mut pub use mod trait match const func range chan type map struct select defer go end then fi done local "
        + "SELECT FROM WHERE JOIN LEFT RIGHT INNER OUTER GROUP BY ORDER INSERT INTO UPDATE DELETE CREATE TABLE VALUES NULL AS AND OR NOT IN IS").Split(' ').ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Finds nonoverlapping spans while preserving original offsets and text.</summary>
    /// <param name="text">The unmodified source text.</param>
    /// <param name="path">The file path used for format selection.</param>
    /// <returns>The lexical spans; unsupported and very large documents use plain text.</returns>
    internal static CodeToken[] Tokens(string text, string? path)
    {
        if (text.Length > MaximumLength || !_extensions.Contains(Path.GetExtension(path ?? string.Empty)))
        {
            return [];
        }

        var result = new List<CodeToken>();
        try
        {
            var matches = Lexemes().Matches(text);
            for (var index = 0; index < matches.Count; index++)
            {
                var match = matches[index];
                if (Kind(match) is { } kind)
                {
                    result.Add(new(match.Index, match.Length, kind));
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return [];
        }

        return [.. result];
    }

    /// <summary>Classifies one matched lexical unit.</summary>
    /// <param name="match">The source match.</param>
    /// <returns>The colored role, or null for an ordinary identifier.</returns>
    private static CodeTokenKind? Kind(Match match)
    {
        if (match.Groups["comment"].Success)
        {
            return CodeTokenKind.Comment;
        }

        if (match.Groups["quoted"].Success)
        {
            return CodeTokenKind.String;
        }

        if (match.Groups["number"].Success)
        {
            return CodeTokenKind.Number;
        }

        if (match.Groups["tag"].Success)
        {
            return CodeTokenKind.Tag;
        }

        return _keywords.Contains(match.Value) ? CodeTokenKind.Keyword : null;
    }

    /// <summary>Gets bounded lexical matching without runtime code generation.</summary>
    /// <returns>The source-generated matcher.</returns>
    [GeneratedRegex(
        """(?<comment>//[^\r\n]*|/\*[\s\S]*?(?:\*/|$)|\#[^\r\n]*|<!--[\s\S]*?(?:-->|$))|"""
        + """(?<quoted>@?"(?:\\.|""|[^"\\])*"|'(?:\\.|[^'\\])*'|`(?:\\.|[^`\\])*`)|"""
        + """(?<tag></?[A-Za-z][\w:.-]*|/?>)|(?<number>\b(?:0[xX][\dA-Fa-f]+|\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)\b)|\b[A-Za-z_]\w*\b""",
        RegexOptions.CultureInvariant,
        100)]
    private static partial Regex Lexemes();
}
