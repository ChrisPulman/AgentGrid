// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows an agent of the public registry.</summary>
/// <param name="agent">The agent.</param>
/// <param name="owner">The list it is added to.</param>
internal sealed class RegistryAgentViewModel(RegistryAgent agent, LocalAgentsViewModel owner) : ViewModel
{
    /// <summary>Gets the name.</summary>
    public string Name => agent.Name;

    /// <summary>Gets the description, and what the agent needs.</summary>
    public string Detail => agent.Package.Length > 0 ? $"{agent.Description} (gets {agent.Package} with {agent.Program})" : $"{agent.Description} (needs {agent.Program} to be installed)";

    /// <summary>Adds the agent to this computer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Add() => owner.Add(agent);
}
