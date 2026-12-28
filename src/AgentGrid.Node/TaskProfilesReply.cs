// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>Machine-readable profile operation result.</summary>
/// <param name="Kind">Profile kind.</param>
/// <param name="Action">Completed operation.</param>
/// <param name="Selected">Selected default.</param>
/// <param name="Projects">Project entries.</param>
/// <param name="Environments">Environment entries without credentials.</param>
internal sealed record TaskProfilesReply(string Kind, string Action, string Selected, TaskProjectProfile[] Projects, TaskEnvironmentProfile[] Environments);
