// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Mcp;

/// <summary>Session-scoped capabilities and resource ownership.</summary>
/// <param name="Info">Displayed grant.</param>
/// <param name="Hash">Capability digest.</param>
/// <param name="Project">Pinned project.</param>
/// <param name="Leader">Original profile.</param>
/// <param name="Tools">Approved tools.</param>
/// <param name="Shared">Optional read-only task.</param>
internal sealed record McpGrant(McpClientInfo Info, string Hash, ProjectInfo Project, NodeProfile Leader, string[] Tools, Guid Shared)
{
    /// <summary>Event sequence within the session.</summary>
    private int _cursor;

    /// <summary>Gets identifiers issued exclusively to this grant.</summary>
    internal HashSet<Guid> Owned { get; } = [];

    /// <summary>Gets accepted operations and their public receipts.</summary>
    internal Dictionary<Guid, (string Digest, string Reply)> Requests { get; } = [];

    /// <summary>Gets recent retained events.</summary>
    internal Queue<(int Cursor, Guid TaskId, string Kind, string Detail)> Events { get; } = new();

    /// <summary>Gets the monotone cursor.</summary>
    internal int Cursor => _cursor;

    /// <summary>Advances the cursor for a new public event.</summary>
    internal void Advance() => _cursor++;
}
