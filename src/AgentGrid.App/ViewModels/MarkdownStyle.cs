// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Tells how a piece of text looks.</summary>
[Flags]
internal enum MarkdownStyle
{
    /// <summary>Like the text around it.</summary>
    None = 0,

    /// <summary>Bold text.</summary>
    Bold = 1 << 0,

    /// <summary>Italic text.</summary>
    Italic = 1 << 1,

    /// <summary>Crossed out.</summary>
    Strike = 1 << 2,

    /// <summary>Text in the font of code.</summary>
    Code = 1 << 3,
}
