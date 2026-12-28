// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>One approved host-bound service identity.</summary>
/// <param name="Id">Stable bot identifier.</param>
/// <param name="Name">Visible identity.</param>
/// <param name="Persona">Approved agent instructions.</param>
/// <param name="Prompt">Fixed task invoked by callers.</param>
/// <param name="Project">Pinned source checkout.</param>
/// <param name="Agent">Only approved local installation and permissions.</param>
/// <param name="SharedMemory">Enable a fresh memory scope per run.</param>
/// <param name="Callers">Approved public pairing fingerprints.</param>
/// <param name="Schedule">Optional UTC recurrence.</param>
internal sealed record BotDefinition(
    Guid Id,
    string Name,
    string Persona,
    string Prompt,
    ProjectInfo Project,
    NodeProfile Agent,
    bool SharedMemory,
    string[] Callers,
    ScheduledTask? Schedule);
