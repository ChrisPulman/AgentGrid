// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Machines;

/// <summary>Operations keyed by the same identifier even during partial failures.</summary>
internal interface IMachineProvider
{
    /// <summary>Obtains a non-billable quote.</summary>
    /// <param name="spec">Owner choices.</param>
    /// <param name="token">Operation deadline.</param>
    /// <returns>The offer.</returns>
    Task<MachineQuote> QuoteAsync(MachineSpec spec, CancellationToken token);

    /// <summary>Starts an isolated machine with enforced spending and lifetime limits.</summary>
    /// <param name="quote">Approved offer.</param>
    /// <param name="deadline">Absolute service expiry.</param>
    /// <param name="token">Start cancellation.</param>
    /// <returns>The authenticated route and checkout.</returns>
    Task<MachineTarget> ProvisionAsync(MachineQuote quote, DateTimeOffset deadline, CancellationToken token);

    /// <summary>Retrieves the workspace snapshot for this lease.</summary>
    /// <param name="quote">Approved offer.</param>
    /// <param name="token">Recovery deadline.</param>
    /// <returns>Local artifact path when available.</returns>
    Task<string> RecoverAsync(MachineQuote quote, CancellationToken token);

    /// <summary>Confirms release of the resources provisioned for this key.</summary>
    /// <param name="quote">Approved offer.</param>
    /// <param name="token">Cleanup deadline.</param>
    /// <returns>The confirmation.</returns>
    Task ReleaseAsync(MachineQuote quote, CancellationToken token);
}
