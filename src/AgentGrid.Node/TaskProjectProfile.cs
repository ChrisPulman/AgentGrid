// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>Names a project directory on an authenticated host.</summary>
/// <param name="Name">Local identity.</param>
/// <param name="Directory">Directory on the selected host.</param>
/// <param name="Installation">Installed provider identity.</param>
/// <param name="Model">Optional model.</param>
/// <param name="Environment">Optional environment.</param>
internal sealed record TaskProjectProfile(string Name, string Directory, string Installation, string Model, string Environment);
