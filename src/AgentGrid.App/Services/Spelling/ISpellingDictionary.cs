// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Knows the words of a language.</summary>
internal interface ISpellingDictionary : IDisposable
{
    /// <summary>Checks a word.</summary>
    /// <param name="word">The word.</param>
    /// <returns>Whether it is spelled right.</returns>
    bool IsRight(string word);

    /// <summary>Finds words that the user may have meant.</summary>
    /// <param name="word">The word.</param>
    /// <returns>The words, the most likely one first.</returns>
    string[] Suggest(string word);
}
