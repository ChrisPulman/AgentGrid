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

    /// <summary>GitHub Copilot.</summary>
    Copilot = 3,

    /// <summary>Grok Build from xAI.</summary>
    Grok = 4,

    /// <summary>The open source agent OpenCode.</summary>
    OpenCode = 5,

    /// <summary>Google Antigravity.</summary>
    Antigravity = 6,

    /// <summary>Meta Muse Code.</summary>
    Muse = 7,

    /// <summary>The Pi coding agent.</summary>
    Pi = 8,

    /// <summary>Vercel fx.</summary>
    Fx = 9,

    /// <summary>The Kiro command line.</summary>
    Kiro = 10,

    /// <summary>Any other agent that speaks the Agent Client Protocol.</summary>
    Other = 100,
}
