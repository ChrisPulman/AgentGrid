// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Machines;

/// <summary>Attaches a short-lived service to just the approved task.</summary>
internal interface IMachineHost
{
    /// <summary>Runs the task through the selected provider on its own machine.</summary>
    /// <param name="quote">Task and cost approval.</param>
    /// <param name="target">Provisioned route and repository.</param>
    /// <param name="token">Cancellation or expiry.</param>
    /// <returns>The lifetime of the task.</returns>
    Task RunAsync(MachineQuote quote, MachineTarget target, CancellationToken token);

    /// <summary>Disconnects the session owned by the lease.</summary>
    /// <param name="id">Lease identifier.</param>
    /// <param name="token">Shutdown deadline.</param>
    /// <returns>Cleanup completion.</returns>
    Task DetachAsync(Guid id, CancellationToken token);
}
