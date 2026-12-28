// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Machines;

/// <summary>Durable ownership and cleanup state for a quoted machine.</summary>
/// <param name="Id">Provisioning idempotency key.</param>
/// <param name="Quote">The exact configuration approved by its owner.</param>
/// <param name="Deadline">Absolute machine expiry.</param>
/// <param name="Status">Current lifecycle phase.</param>
/// <param name="Detail">Actionable status without provider output.</param>
/// <param name="Recovery">Recovered local workspace artifact.</param>
internal sealed record MachineLease(Guid Id, MachineQuote Quote, DateTimeOffset Deadline, string Status, string Detail, string Recovery)
{
    /// <summary>Gets whether the foreground task ended.</summary>
    public bool Detached { get; init; }

    /// <summary>Gets whether a recovery attempt was confirmed.</summary>
    public bool Recovered { get; init; }

    /// <summary>Gets whether resource release was confirmed.</summary>
    public bool Released { get; init; }

    /// <summary>Gets whether storage or cleanup needs another reviewed attempt.</summary>
    public bool NeedsAttention { get; init; }

    /// <summary>Gets a sanitized reason for provisioning or task failure.</summary>
    public string Failure { get; init; } = string.Empty;

    /// <summary>Gets the original terminal outcome while cleanup progresses.</summary>
    public string Outcome { get; init; } = string.Empty;

    /// <summary>Gets whether the task can still be stopped.</summary>
    public bool CanCancel => Status is MachineCoordinator.Provisioning or MachineCoordinator.Running;

    /// <summary>Gets whether cleanup can be retried without reprovisioning.</summary>
    public bool CanRetry => Status == MachineCoordinator.CleanupNeeded;
}
