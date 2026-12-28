// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>The lexical roles colored by the source editor.</summary>
internal enum CodeTokenKind
{
    /// <summary>A reserved language word.</summary>
    Keyword = 0,

    /// <summary>A quoted literal.</summary>
    String = 1,

    /// <summary>A source comment.</summary>
    Comment = 2,

    /// <summary>A numeric literal.</summary>
    Number = 3,

    /// <summary>A markup tag.</summary>
    Tag = 4,
}
