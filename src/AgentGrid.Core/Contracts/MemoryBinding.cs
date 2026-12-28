// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Identifies a leader-owned store without granting any authority to open it.</summary>
/// <param name="Id">Opaque store identifier.</param>
/// <param name="Owner">Selected host.</param>
/// <param name="Generation">Monotonically advancing ownership generation.</param>
/// <param name="Project">Project boundary, empty outside a project.</param>
internal readonly record struct MemoryBinding(Guid Id, Guid Owner, int Generation, Guid Project);
