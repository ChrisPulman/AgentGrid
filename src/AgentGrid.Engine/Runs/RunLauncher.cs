// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Engine.Runs;

/// <summary>Hands a run to the driver of its agent.</summary>
/// <param name="catalog">The installed agents.</param>
internal sealed class RunLauncher(AgentCatalog catalog)
{
    /// <summary>Runs an agent to the end of its turn and records how it ended.</summary>
    /// <param name="run">The run.</param>
    /// <returns>A task that ends with the agent.</returns>
    internal async Task LaunchAsync(RunExecution run)
    {
        var id = run.Request.InstallationId;
        if (!catalog.TryFind(id, out var agent, out var driver))
        {
            run.Log.SetPhase(0, new(RunPhase.Failed, RunFailure.Refused, "This agent is no longer attached to the host."));
            return;
        }

        try
        {
            var outcome = await driver.RunAsync(agent, run.Request, run, run.Stopping).ConfigureAwait(false);

            // The limit is published before the run ends, so an orchestrator never picks the same node again by mistake.
            if (outcome.Reason == RunFailure.UsageLimit)
            {
                catalog.SetLimited(id, outcome.ResetsAt);
            }

            var phase = outcome.Reason == RunFailure.None ? RunPhase.Completed : RunPhase.Failed;
            run.Log.SetPhase(0, new(phase, outcome.Reason, outcome.Message));
        }
        catch (OperationCanceledException)
        {
            run.Log.SetPhase(0, run.StopReason);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException or System.Text.Json.JsonException)
        {
            run.Log.SetPhase(0, new(RunPhase.Failed, RunFailure.Agent, exception.Message));
        }
    }
}
