// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Bundles;
using AgentGrid.Engine.Credentials;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Managed;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.SharedTools;
using AgentGrid.Engine.TestDevices;

namespace AgentGrid.Engine.Runs;

/// <summary>Hands a run to the driver of its agent.</summary>
/// <param name="catalog">The installed agents.</param>
/// <param name="workspaces">The copies of projects.</param>
/// <param name="files">The files of prompts.</param>
/// <param name="bundles">The owner-approved bundles belonging to this node store.</param>
/// <param name="policies">The policies of this node owner.</param>
/// <param name="node">Node profile for scoped tool permissions.</param>
internal sealed class RunLauncher(AgentCatalog catalog, Workspaces workspaces, PromptFiles files, BundleStore bundles, ProjectPolicies policies, string node)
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

        if (catalog.IsUpdating(id))
        {
            run.Log.SetPhase(0, new(RunPhase.Failed, RunFailure.Refused, "This agent is being updated."));
            return;
        }

        try
        {
            run.DeniedTools = policies.Authorize(run.Request, driver.Kind, driver.IsCloud);
            run.IsCloud = driver.IsCloud;
            var prepared = await ContinueAsync(run).ConfigureAwait(false);
            if (await AdmitAsync(run, prepared).ConfigureAwait(false) is not { } admission)
            {
                return;
            }

            var (request, enableTools) = admission;
            request = request with { BundleDirectories = bundles.Prepare(run.Request.WorkingDirectory, agent.Kind, request.Permission, driver.IsCloud) };
            run.Stopping.ThrowIfCancellationRequested();
            var installed = Array.Find(catalog.Inventory, entry => entry.Id == id);
            await using var tools = new SharedToolTurn(node, run.ToolOwner, run.Activity);
            if (enableTools)
            {
                request = tools.Prepare(request, installed, driver.IsCloud);
            }

            (agent, request) = await PrepareDeviceAsync(agent, request, run).ConfigureAwait(false);
            var outcome = await SecretTurn.RunAsync(node, driver, agent, request, run).ConfigureAwait(false);

            FinishProvider(request, run, outcome);
            if (outcome.Reason == RunFailure.UsageLimit)
            {
                // The orchestrator collects partial edits before handing off. Forget or scheduler cleanup releases the copy.
                return;
            }
        }
        catch (OperationCanceledException)
        {
            if (run.IsStopped || !run.WasInterrupted)
            {
                run.Log.SetPhase(0, run.StopReason);
            }
        }
        catch (Exception exception) when (IsLaunchFailure(exception))
        {
            Complete(run, new(RunPhase.Failed, RunFailure.Agent, exception.Message));
        }
        finally
        {
            run.Controls = null;
        }

        if (run.Log.Phase.IsFinished && run.Log.Phase != RunPhase.Completed)
        {
            // Other failed or cancelled runs have no changes to collect.
            Release(run.Request);
        }
    }

    /// <summary>Deletes the copy of the project a run worked on.</summary>
    /// <param name="request">The run.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void Release(RunRequest request) => workspaces.Release(request);

    /// <summary>Recognizes failures reported by agent protocols and workspace preparation.</summary>
    /// <param name="exception">The failure.</param>
    /// <returns>Whether the failure can be reported to the run.</returns>
    private static bool IsLaunchFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or System.Text.Json.JsonException;

    /// <summary>Records an outcome or keeps it until an external job is resumed.</summary>
    /// <param name="run">The run.</param>
    /// <param name="completion">The outcome.</param>
    private static void Complete(RunExecution run, PhaseChange completion)
    {
        if (run.IsStopped)
        {
            run.Log.SetPhase(0, run.StopReason);
            return;
        }

        if (!run.PauseRequested && !run.WasInterrupted)
        {
            run.Log.SetPhase(0, completion);
            return;
        }

        if (run.IsCloud)
        {
            run.DeferredCompletion = completion;
        }
    }

    /// <summary>Skips discovery and existing grants when the task selected another execution host.</summary>
    /// <param name="agent">Installed provider.</param>
    /// <param name="request">The routed turn.</param>
    /// <param name="run">Authenticated execution.</param>
    /// <returns>The agent and request ready for the provider.</returns>
    private async Task<(AgentSpec Agent, RunRequest Request)> PrepareDeviceAsync(AgentSpec agent, RunRequest request, RunExecution run)
    {
        if (request.Device == TaskDeviceRouting.Elsewhere)
        {
            return (agent, request with { Device = null });
        }

        request = await EmulatorAwareness.AddAsync(request, run.HostId, run.IsCloud, node, run.DeviceOwner, run.Stopping).ConfigureAwait(false);
        return (PrepareDeviceAgent(agent, request, run), request);
    }

    /// <summary>Places approved task device access only on the private runtime agent clone.</summary>
    /// <param name="agent">Catalog entry.</param>
    /// <param name="request">Prepared run.</param>
    /// <param name="run">Authenticated execution.</param>
    /// <returns>Runtime agent with optional local capability.</returns>
    private AgentSpec PrepareDeviceAgent(AgentSpec agent, RunRequest request, RunExecution run)
    {
        var deviceEnvironment = TaskDeviceRelay.Environment(request, run.HostId, run.IsCloud, node, run.DeviceOwner);
        if (deviceEnvironment.Count == 0)
        {
            return agent;
        }

        var environment = new Dictionary<string, string>(agent.Environment, StringComparer.Ordinal);
        foreach (var entry in deviceEnvironment)
        {
            environment[entry.Key] = entry.Value;
        }

        return agent with { Environment = environment };
    }

    /// <summary>Checks managed limits before starting any provider.</summary>
    /// <param name="run">The approved node run.</param>
    /// <param name="request">The prepared checkout.</param>
    /// <returns>The effective request, or null after a refusal.</returns>
    private async Task<(RunRequest Request, bool Tools)?> AdmitAsync(RunExecution run, RunRequest request)
    {
        try
        {
            return await new ManagedPolicy(node).AuthorizeAsync(request, run.IsCloud, run.Stopping).ConfigureAwait(false);
        }
        catch (InvalidOperationException error)
        {
            Complete(run, new(RunPhase.Failed, RunFailure.Refused, error.Message));
            Release(run.Request);
            return null;
        }
    }

    /// <summary>Publishes provider availability before reporting the result to the orchestrator.</summary>
    /// <param name="request">The effective turn.</param>
    /// <param name="run">The active execution.</param>
    /// <param name="outcome">The result.</param>
    private void FinishProvider(RunRequest request, RunExecution run, in RunOutcome outcome)
    {
        PublishServers(request, run);
        if (outcome.Reason == RunFailure.UsageLimit)
        {
            catalog.SetLimited(request.InstallationId, outcome.Account, outcome.ResetsAt);
        }

        Complete(run, new(outcome.Reason == RunFailure.None ? RunPhase.Completed : RunPhase.Failed, outcome.Reason, outcome.Message));
    }

    /// <summary>Excludes ephemeral overrides from the native provider inventory.</summary>
    /// <param name="request">Prepared overrides.</param>
    /// <param name="run">Observed server names.</param>
    private void PublishServers(RunRequest request, RunExecution run)
    {
        if (request.SharedMemory)
        {
            _ = run.Servers.Remove(MemoryServer.Name);
        }

        foreach (var name in request.SharedServers.Keys)
        {
            _ = run.Servers.Remove(name);
        }

        catalog.SetServers(request.InstallationId, run.Servers);
    }

    /// <summary>Reuses a prepared workspace and resumes its conversation.</summary>
    /// <param name="run">The run.</param>
    /// <returns>The prepared request.</returns>
    private async Task<RunRequest> ContinueAsync(RunExecution run)
    {
        if (run.PreparedRequest is not { } prepared)
        {
            run.PreparedRequest = await PrepareAsync(run).ConfigureAwait(false);
            return run.PreparedRequest;
        }

        const string continuation = "Continue the task from where you stopped when it was paused. "
            + "Preserve and inspect the existing work before making further changes.";
        return prepared with
        {
            SessionId = run.SessionId,
            Instructions = $"{prepared.Instructions}\n\n{continuation}",
        };
    }

    /// <summary>Gives a run its files and its own copy of the project.</summary>
    /// <param name="run">The run.</param>
    /// <returns>The request with the places on this host.</returns>
    private async Task<RunRequest> PrepareAsync(RunExecution run)
    {
        var request = files.Place(run.Request);
        return request.ProjectId == Guid.Empty
            ? request
            : request with { WorkingDirectory = await workspaces.CheckOutAsync(request, run.Stopping).ConfigureAwait(false) };
    }
}
