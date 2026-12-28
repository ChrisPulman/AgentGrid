// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>A bounded, inert mathematical layout tree.</summary>
/// <param name="Kind">The layout operation.</param>
/// <param name="Text">Literal glyphs.</param>
/// <param name="Children">Operands in reading order.</param>
internal sealed record MathNode(MathKind Kind, string Text, IReadOnlyList<MathNode> Children);
