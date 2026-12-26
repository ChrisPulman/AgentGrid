// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Is one part of a Markdown text.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Text">The text, still with the marks of single words.</param>
/// <param name="Level">How deep an entry is inside of other entries.</param>
/// <param name="Marker">The bullet or number of an entry.</param>
internal readonly record struct MarkdownBlock(MarkdownKind Kind, string Text, int Level = 0, string Marker = "");
