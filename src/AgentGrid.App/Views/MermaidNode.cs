// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Views;

/// <summary>A text-only node in the supported Mermaid flowchart subset.</summary>
/// <param name="Id">The stable identifier.</param>
/// <param name="Label">The literal visible label.</param>
/// <param name="Shape">The box, round, circle or decision shape.</param>
internal sealed record MermaidNode(string Id, string Label, string Shape);
