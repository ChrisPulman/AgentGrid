// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Is an entry of a list from which the user picks a setting.</summary>
/// <param name="Value">What the agent gets, or an empty string for its own choice.</param>
/// <param name="Name">What the user sees.</param>
/// <param name="Detail">What else there is to know, or an empty string.</param>
internal sealed record Choice(string Value, string Name, string Detail)
{
    /// <summary>Gets what to show next to the mouse, or <see langword="null"/> when there is nothing to say.</summary>
    public string? Tip => Detail.Length > 0 ? Detail : null;

    /// <summary>Describes it for a screen reader.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => Name;
}
