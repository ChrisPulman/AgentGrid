// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Reporting;

/// <summary>A provider observation; pool identifiers describe accounts, never credentials.</summary>
internal sealed record QuotaSample
{
    /// <summary>Gets the explicit shared account pool.</summary>
    public string PoolId { get; init; } = string.Empty;

    /// <summary>Gets the independent limit window within the pool.</summary>
    public string Window { get; init; } = string.Empty;

    /// <summary>Gets the provider display name.</summary>
    public string Provider { get; init; } = string.Empty;

    /// <summary>Gets the observation source.</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>Gets when the source observed this value.</summary>
    public DateTimeOffset ObservedAt { get; init; }

    /// <summary>Gets the next reset, when known.</summary>
    public DateTimeOffset? ResetsAt { get; init; }

    /// <summary>Gets the number used in the source's units.</summary>
    public decimal? Used { get; init; }

    /// <summary>Gets the limit in the same units.</summary>
    public decimal? Limit { get; init; }

    /// <summary>Gets the used percentage, when supplied instead of units.</summary>
    public decimal? UsedPercent { get; init; }

    /// <summary>Gets a value indicating whether the source reports incomplete information.</summary>
    public bool IsPartial { get; init; }

    /// <summary>Gets a value indicating whether the source is disconnected or stale.</summary>
    public bool IsStale { get; init; }

    /// <summary>Gets an optional display label for an unmapped installation.</summary>
    internal string LocalLabel { get; init; } = string.Empty;
}
