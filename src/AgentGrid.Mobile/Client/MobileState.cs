// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Mobile;

namespace AgentGrid.Mobile.Client;

/// <summary>The complete encrypted phone snapshot.</summary>
internal sealed record MobileState
{
    /// <summary>Gets the last confirmed permissions for this Master.</summary>
    public MobileGrants? Grants { get; init; }

    /// <summary>Gets inactive Master snapshots, each without nested snapshots.</summary>
    public MobileState[] OtherMasters { get; init; } = [];

    /// <summary>Gets the paired endpoint.</summary>
    public MobileEndpoint? Endpoint { get; init; }

    /// <summary>Gets whether native alerts were enabled for this pairing.</summary>
    public bool AlertsEnabled { get; init; }

    /// <summary>Gets the cached task list.</summary>
    public MobileTask[] Tasks { get; init; } = [];

    /// <summary>Gets the last task detail.</summary>
    public MobileDetail? Detail { get; init; }

    /// <summary>Gets pending follow-ups in submission order.</summary>
    public MobileRequest[] Outbox { get; init; } = [];
}
