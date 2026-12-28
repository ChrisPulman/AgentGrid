// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Client;

/// <summary>A node-local test target.</summary>
/// <param name="Id">Opaque driver identifier.</param>
/// <param name="Name">Display name.</param>
internal sealed record DeviceTarget(string Id, string Name);
