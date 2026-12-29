// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Names the parts that a Markdown text consists of.</summary>
internal enum MarkdownKind
{
    /// <summary>A paragraph.</summary>
    Text = 0,

    /// <summary>A heading.</summary>
    Heading = 1,

    /// <summary>An entry of a list.</summary>
    Item = 2,

    /// <summary>A quotation.</summary>
    Quote = 3,

    /// <summary>A line across the page.</summary>
    Rule = 4,

    /// <summary>A table. Its text has a line for each row.</summary>
    Table = 5,

    /// <summary>A fenced code block whose content stays literal.</summary>
    Code = 6,
}
