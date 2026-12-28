// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Reporting;

/// <summary>A deduplicated account window suitable for display.</summary>
/// <param name="PoolId">The shared pool.</param>
/// <param name="Window">The independent window.</param>
/// <param name="UsedPercent">The used percentage, or unknown.</param>
/// <param name="ObservedAt">The selected observation timestamp.</param>
/// <param name="ResetsAt">The reported reset.</param>
/// <param name="IsStale">Whether the value must not be treated as current capacity.</param>
/// <param name="IsPartial">Whether coverage is incomplete.</param>
/// <param name="Details">Readable provenance and quality details.</param>
internal sealed record FleetQuotaRow(
    string PoolId,
    string Window,
    decimal? UsedPercent,
    DateTimeOffset ObservedAt,
    DateTimeOffset? ResetsAt,
    bool IsStale,
    bool IsPartial,
    string Details);
