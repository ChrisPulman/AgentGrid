// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>The local profile snapshot.</summary>
/// <param name="Project">Selected project.</param>
/// <param name="Environment">Selected environment.</param>
/// <param name="Projects">Registered project defaults.</param>
/// <param name="Environments">References to owner credential files.</param>
internal sealed record TaskProfilesData(string Project, string Environment, TaskProjectProfile[] Projects, TaskEnvironmentProfile[] Environments);
