// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Holds how the prompt is checked for spelling.</summary>
internal sealed record SpellingSettings
{
    /// <summary>Gets a value indicating whether it is checked.</summary>
    public bool IsOn { get; init; } = true;

    /// <summary>Gets the languages, or none to use the one of this computer.</summary>
    public string[] Languages { get; init; } = [];

    /// <summary>Gets the words that the user has added.</summary>
    public string[] Words { get; init; } = [];
}
