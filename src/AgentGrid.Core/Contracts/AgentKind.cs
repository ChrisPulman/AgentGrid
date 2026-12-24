// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Identifies the agent product behind an installation.</summary>
internal enum AgentKind
{
    /// <summary>No agent has been identified.</summary>
    None = 0,

    /// <summary>Anthropic Claude Code.</summary>
    Claude = 1,

    /// <summary>OpenAI Codex.</summary>
    Codex = 2,
}
