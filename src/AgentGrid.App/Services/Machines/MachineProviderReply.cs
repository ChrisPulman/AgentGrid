// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Machines;

/// <summary>Receives the bounded result of one provider operation.</summary>
internal sealed record MachineProviderReply
{
    /// <summary>Gets the contract version.</summary>
    public int Version { get; init; }

    /// <summary>Gets the transaction issued by this Master.</summary>
    public Guid Id { get; init; }

    /// <summary>Gets the total maximum USD charge for the requested lifetime.</summary>
    public decimal CostUsd { get; init; }

    /// <summary>Gets the last instant at which the quote can be accepted.</summary>
    public DateTimeOffset ValidUntil { get; init; }

    /// <summary>Gets the server-enforced resource expiry.</summary>
    public DateTimeOffset Deadline { get; init; }

    /// <summary>Gets whether the provider enforces the total budget.</summary>
    public bool BudgetEnforced { get; init; }

    /// <summary>Gets whether the provider releases resources at expiry without the Master.</summary>
    public bool LifetimeEnforced { get; init; }

    /// <summary>Gets a human-readable quote explanation.</summary>
    public string Summary { get; init; } = string.Empty;

    /// <summary>Gets the configured SSH alias of the isolated node.</summary>
    public string Alias { get; init; } = string.Empty;

    /// <summary>Gets the absolute native checkout on that node.</summary>
    public string Checkout { get; init; } = string.Empty;

    /// <summary>Gets the durable local artifact recovered before release.</summary>
    public string Recovery { get; init; } = string.Empty;

    /// <summary>Gets whether every transaction-owned resource has been released.</summary>
    public bool Released { get; init; }
}
