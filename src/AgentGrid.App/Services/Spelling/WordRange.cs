// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Is the place of a word in a text.</summary>
/// <param name="Start">Where it starts.</param>
/// <param name="Length">Its length.</param>
internal readonly record struct WordRange(int Start, int Length)
{
    /// <summary>Gets the place behind the word.</summary>
    public int End => Start + Length;
}
