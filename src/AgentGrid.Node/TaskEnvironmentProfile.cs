// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Node;

/// <summary>Names an existing owner credential file.</summary>
/// <param name="Name">Local identity.</param>
/// <param name="Config">Absolute local file path.</param>
internal sealed record TaskEnvironmentProfile(string Name, string Config)
{
    /// <summary>Gets a value indicating whether the CLI owns this credential file.</summary>
    public bool Managed { get; init; }

    /// <summary>Gets the stable non-secret identity of the independently paired CLI device.</summary>
    public string DeviceId { get; init; } = string.Empty;
}
