// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Views;

/// <summary>The visual roles of characters retained in the raw draft.</summary>
[Flags]
internal enum PromptFormat
{
    /// <summary>Ordinary source.</summary>
    None = 0,

    /// <summary>Strong emphasis, matching the shared Markdown style.</summary>
    Bold = 1 << 0,

    /// <summary>Emphasis, matching the shared Markdown style.</summary>
    Italic = 1 << 1,

    /// <summary>Deleted text, matching the shared Markdown style.</summary>
    Strike = 1 << 2,

    /// <summary>Literal code, matching the shared Markdown style.</summary>
    Code = 1 << 3,

    /// <summary>Visible source delimiters.</summary>
    Muted = 1 << 4,

    /// <summary>A link label or address.</summary>
    Link = 1 << 5,

    /// <summary>A heading's content.</summary>
    Heading = 1 << 6,
}
