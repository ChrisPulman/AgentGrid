// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.App.ViewModels;

/// <summary>Captures word boundaries and capacity without retaining the draft in the voice dialog.</summary>
internal readonly record struct VoiceInsertion
{
    /// <summary>Whether the preceding character ends a word.</summary>
    private readonly bool _left;

    /// <summary>Whether the following character begins a word.</summary>
    private readonly bool _right;

    /// <summary>The remaining space before separators, or null for an unlimited draft.</summary>
    private readonly int? _remaining;

    /// <summary>Initializes a new instance of the <see cref="VoiceInsertion"/> struct.</summary>
    /// <param name="draft">Original draft.</param>
    /// <param name="caret">Position in the original draft.</param>
    /// <param name="maximum">Editor limit, or zero when unlimited.</param>
    internal VoiceInsertion(string draft, int caret, int maximum)
    {
        _left = caret > 0 && char.IsLetterOrDigit(draft[caret - 1]);
        _right = caret < draft.Length && char.IsLetterOrDigit(draft[caret]);
        _remaining = maximum > 0 ? maximum - draft.Length : null;
    }

    /// <summary>Checks the full insertion including any new word separators.</summary>
    /// <param name="text">Proposed speech.</param>
    /// <returns>Whether inserting would preserve all existing text.</returns>
    internal bool Fits(string text) => text.Length <= Limit(text);

    /// <summary>Calculates how many characters the editor can accept.</summary>
    /// <param name="text">Proposed speech.</param>
    /// <returns>The available length excluding inserted spaces.</returns>
    internal int Limit(string text) => _remaining is int space
        ? Math.Max(0, space - Prefix(text).Length - Suffix(text).Length)
        : int.MaxValue;

    /// <summary>Separates the transcript from adjacent words.</summary>
    /// <param name="text">Proposed speech.</param>
    /// <returns>The text to insert.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal string Format(string text) => string.Concat(Prefix(text), text, Suffix(text));

    /// <summary>Chooses a leading space only between words.</summary>
    /// <param name="text">Proposed speech.</param>
    /// <returns>The leading separator.</returns>
    private string Prefix(string text) => _left && text.Length > 0 && char.IsLetterOrDigit(text[0]) ? " " : string.Empty;

    /// <summary>Separates the last spoken word or punctuation from the following word.</summary>
    /// <param name="text">Proposed speech.</param>
    /// <returns>The trailing separator.</returns>
    private string Suffix(string text) => _right && text.Length > 0 && !char.IsWhiteSpace(text[^1]) ? " " : string.Empty;
}
