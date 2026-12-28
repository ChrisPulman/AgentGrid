// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Views;

/// <summary>A literal labeled connection between two flowchart nodes.</summary>
/// <param name="From">The source identifier.</param>
/// <param name="To">The target identifier.</param>
/// <param name="Label">The optional literal edge label.</param>
/// <param name="Arrow">Whether the edge has a directional arrowhead.</param>
internal sealed record MermaidEdge(string From, string To, string Label, bool Arrow);
