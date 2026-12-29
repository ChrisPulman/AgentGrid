// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>What all agents in the cloud have in common.</summary>
internal static class CloudRules
{
    /// <summary>The title of what came back from the cloud.</summary>
    internal const string Result = "Changes from the cloud";

    /// <summary>Checks whether an agent in the cloud can keep to what a run asks for.</summary>
    /// <param name="request">The run.</param>
    /// <returns>Why it cannot, or an empty string.</returns>
    internal static string Check(RunRequest request)
    {
        if (request.Permission == PermissionLevel.Supervised)
        {
            return "An agent in the cloud cannot ask before it acts. Give this node the access AutoEdit in Settings, Nodes, or let it only read.";
        }

        return request.Files.Length > 0 ? "An agent in the cloud does not get files that are attached to a prompt. Use an agent on a computer for them." : string.Empty;
    }

    /// <summary>Joins the instructions of the node and the task.</summary>
    /// <param name="request">The run.</param>
    /// <param name="note">What the agent has to know about its place.</param>
    /// <returns>The text for the agent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Write(RunRequest request, string note) =>
        string.Join("\n\n", Array.FindAll([ProviderIdentity.Combine(request.Instructions), request.Prompt, note], static part => part.Length > 0));
}
