// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Decides what an agent may do. The agents ask for everything, and the access level answers.</summary>
/// <param name="level">The access of the run.</param>
/// <param name="folder">The folder the agent works in.</param>
internal sealed class AcpAccess(PermissionLevel level, string folder)
{
    /// <summary>Gets the working folder.</summary>
    public string Folder => folder;

    /// <summary>Gets a value indicating whether the agent should only plan.</summary>
    public bool IsReadOnly => level == PermissionLevel.ReadOnly;

    /// <summary>Gets a value indicating whether the agent need not ask.</summary>
    public bool IsFull => level == PermissionLevel.Full;

    /// <summary>Answers a question that needs no person.</summary>
    /// <param name="tool">What the agent wants to do.</param>
    /// <returns>The answer, or null when a person has to decide.</returns>
    internal bool? Decide(AcpToolCall tool) => level switch
    {
        PermissionLevel.Full => true,

        // An agent only asks to read when it is something unusual, such as a file elsewhere.
        PermissionLevel.ReadOnly when tool.Kind != AcpToolKind.Read => false,

        // These agents ask about every command. Only a change elsewhere is worth a question.
        PermissionLevel.AutoEdit when tool.Kind != AcpToolKind.Edit || tool.IsInside => true,
        _ => null,
    };

    /// <summary>Checks whether an agent has changed the project although it had to ask first.</summary>
    /// <param name="tool">What the agent has done.</param>
    /// <returns>Whether the agent broke the rule.</returns>
    internal bool IsBroken(AcpToolCall tool) =>
        level is PermissionLevel.ReadOnly or PermissionLevel.Supervised && tool is { Kind: AcpToolKind.Edit, IsInside: true, WasAsked: false };
}
