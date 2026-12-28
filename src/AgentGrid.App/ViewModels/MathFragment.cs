// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>A source-preserving fragment of a mathematical document.</summary>
/// <param name="Source">The original text, including delimiters.</param>
/// <param name="Expression">The expression without delimiters, or null for prose.</param>
/// <param name="IsDisplay">Whether it occupies a separate line.</param>
internal readonly record struct MathFragment(string Source, string? Expression, bool IsDisplay);
