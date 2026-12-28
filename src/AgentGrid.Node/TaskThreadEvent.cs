// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>A public retained event.</summary>
/// <param name="Sequence">The host sequence.</param>
/// <param name="Lane">The agent lane.</param>
/// <param name="Type">The event type.</param>
/// <param name="Text">The bounded public text.</param>
internal sealed record TaskThreadEvent(uint Sequence, int Lane, string Type, string Text);
