// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>Names an existing owner credential file.</summary>
/// <param name="Name">Local identity.</param>
/// <param name="Config">Absolute local file path.</param>
internal sealed record TaskEnvironmentProfile(string Name, string Config);
