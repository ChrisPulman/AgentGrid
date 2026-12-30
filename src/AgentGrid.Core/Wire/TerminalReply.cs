// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Wire;

/// <summary>Reports terminal state and incremental output.</summary>
internal sealed record TerminalReply
{
    /// <summary>Gets the session id.</summary>
    public Guid SessionId { get; init; }

    /// <summary>Gets installed optional shell IDs, or null when the node does not report them.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Shells { get; init; }

    /// <summary>Gets terminal-only programs discovered on the authorized computer.</summary>
    public CliProfile[] Programs { get; init; } = [];

    /// <summary>Gets the error.</summary>
    public string Error { get; init; } = string.Empty;

    /// <summary>Gets the output.</summary>
    public string Output { get; init; } = string.Empty;

    /// <summary>Gets the next sequence.</summary>
    public long NextSequence { get; init; }

    /// <summary>Gets the cursor.</summary>
    public long Cursor { get; init; }

    /// <summary>Gets the truncated.</summary>
    public bool Truncated { get; init; }

    /// <summary>Gets the closed.</summary>
    public bool Closed { get; init; }
}
