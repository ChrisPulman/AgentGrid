// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Supported mathematical layout operations.</summary>
internal enum MathKind
{
    /// <summary>A sequence of atoms.</summary>
    Row = 0,
    /// <summary>Literal glyphs.</summary>
    Text = 1,
    /// <summary>Numerator followed by denominator.</summary>
    Fraction = 2,
    /// <summary>A square root.</summary>
    Root = 3,
    /// <summary>A base followed by a superscript.</summary>
    Superscript = 4,
    /// <summary>A base followed by a subscript.</summary>
    Subscript = 5,
}
