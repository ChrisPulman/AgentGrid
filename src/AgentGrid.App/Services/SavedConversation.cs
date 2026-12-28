// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>The durable history of one conversation.</summary>
/// <param name="Entries">Its operations in display order.</param>
/// <param name="IsHistory">Whether it was first discovered after completion.</param>
/// <param name="LogId">The current host log whose events were retained.</param>
/// <param name="QueueReleased">Whether the user released the queue after a failure.</param>
/// <param name="Name">The conversation's durable user supplied name.</param>
/// <param name="Leader">The agent profile that can continue the retained session.</param>
internal sealed record SavedConversation(SavedConversationEntry[] Entries, bool IsHistory, Guid LogId, bool QueueReleased, string Name, NodeProfile? Leader)
{
    /// <summary>Gets whether the last submitted turn used shared memory.</summary>
    public bool SharedMemory { get; init; }

    /// <summary>Gets whether the last submitted turn allowed cloud recall.</summary>
    public bool AllowCloudMemory { get; init; }

    /// <summary>Gets the identity of an explicitly resumed native session.</summary>
    public string ImportKey { get; init; } = string.Empty;

    /// <summary>Gets the source of an independent conversation branch.</summary>
    public ConversationBranch? Branch { get; init; }

    /// <summary>Gets the Master's local inbox state across turns and reconnects.</summary>
    public InboxState Triage { get; init; } = new();
}
