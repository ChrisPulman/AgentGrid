// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Automation;

/// <summary>One occurrence, including any associated task.</summary>
/// <param name="Id">Occurrence ID.</param>
/// <param name="RouteId">Owning route.</param>
/// <param name="At">Delivery time.</param>
/// <param name="Status">Execution state.</param>
/// <param name="Detail">Source or diagnostic.</param>
/// <param name="ChildId">Journaled task identifier.</param>
internal sealed record AutomationDelivery(
    Guid Id,
    Guid RouteId,
    DateTimeOffset At,
    string Status,
    string Detail,
    Guid ChildId)
{
    /// <summary>Gets the original trusted source summary for retries.</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>Gets the required commit.</summary>
    public string Commit { get; init; } = string.Empty;

    /// <summary>Gets the GitHub delivery ID for replay protection.</summary>
    public Guid ExternalId { get; init; }

    /// <summary>Gets the signed payload fingerprint.</summary>
    public string Digest { get; init; } = string.Empty;

    /// <summary>Gets the related issue or pull request number.</summary>
    public int Number { get; init; }

    /// <summary>Gets the prior attempt for manual retries.</summary>
    public Guid RetryOf { get; init; }
}
