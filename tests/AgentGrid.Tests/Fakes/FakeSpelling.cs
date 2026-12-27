// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;

namespace AgentGrid.Tests.Fakes;

/// <summary>Has two small dictionaries for tests.</summary>
internal sealed class FakeSpelling : ISpellingSource, ISpellingDictionary
{
    /// <summary>The first language.</summary>
    internal const string English = "en-GB";

    /// <summary>The second language.</summary>
    internal const string German = "de-DE";

    /// <summary>The words of each language.</summary>
    private readonly Dictionary<string, string[]> _words = [];

    /// <summary>The words of an open dictionary.</summary>
    private readonly string[] _open;

    /// <summary>Initializes a new instance of the <see cref="FakeSpelling"/> class.</summary>
    public FakeSpelling()
    {
        _open = [];
        _words[English] = ["please", "check", "the", "grid", "agent", "it's", "again", "and", "write"];
        _words[German] = ["bitte", "das"];
    }

    /// <summary>Initializes a new instance of the <see cref="FakeSpelling"/> class.</summary>
    /// <param name="words">The words of the dictionary.</param>
    private FakeSpelling(string[] words) => _open = words;

    /// <inheritdoc/>
    public string[] Languages => [.. _words.Keys];

    /// <inheritdoc/>
    public string Preferred => "en-US";

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string Describe(string language) => language == English ? "English" : "German";

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ISpellingDictionary Open(string language) => new FakeSpelling(_words[language]);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsRight(string word) => Array.IndexOf(_open, word.ToLowerInvariant()) >= 0;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string[] Suggest(string word) => Array.FindAll(_open, known => known[0] == word[0]);

    /// <inheritdoc/>
    public void Dispose()
    {
        // There is nothing to close.
    }
}
