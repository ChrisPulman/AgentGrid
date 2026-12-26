// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Is a piece of text that looks the same from start to end.</summary>
/// <param name="Text">The text without marks.</param>
/// <param name="Style">How it looks.</param>
/// <param name="Link">Where it leads, or an empty string.</param>
internal readonly record struct MarkdownSpan(string Text, MarkdownStyle Style, string Link = "");
