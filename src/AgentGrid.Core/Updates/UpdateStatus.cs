// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Updates;

/// <summary>Tells a master about the update of a host.</summary>
/// <param name="State">How far it is.</param>
/// <param name="Version">The new version, or an empty string.</param>
/// <param name="Problem">What is wrong or what to do, or an empty string.</param>
/// <param name="Missing">The hashes of the files the host needs.</param>
internal sealed record UpdateStatus(UpdateState State, string Version, string Problem, string[] Missing)
{
    /// <summary>Gets the status of a host that has nothing to do.</summary>
    public static UpdateStatus None { get; } = new(UpdateState.None, string.Empty, string.Empty, []);
}
