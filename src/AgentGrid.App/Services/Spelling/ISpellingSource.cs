// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Finds the dictionaries of this computer.</summary>
internal interface ISpellingSource
{
    /// <summary>Gets the languages that can be checked, such as en-GB.</summary>
    string[] Languages { get; }

    /// <summary>Gets the language of the user, which may have no dictionary.</summary>
    string Preferred { get; }

    /// <summary>Gets the name of a language as people write it.</summary>
    /// <param name="language">The language.</param>
    /// <returns>The name, or its short form when there is no other.</returns>
    string Describe(string language);

    /// <summary>Opens a dictionary.</summary>
    /// <param name="language">The language.</param>
    /// <returns>The dictionary, or <see langword="null"/> when it cannot be read.</returns>
    ISpellingDictionary? Open(string language);
}
