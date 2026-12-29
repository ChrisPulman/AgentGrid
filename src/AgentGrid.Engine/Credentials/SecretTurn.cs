// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Engine.Credentials;

/// <summary>Limits the execution lifetime of a provider with host-managed credentials.</summary>
internal static class SecretTurn
{
    /// <summary>Launches the approved process without mutating the catalog or wire request.</summary>
    /// <param name="node">Private node directory.</param>
    /// <param name="driver">The provider driver.</param>
    /// <param name="agent">Original catalog entry.</param>
    /// <param name="request">The prepared turn.</param>
    /// <param name="run">Live execution.</param>
    /// <returns>The sanitized result.</returns>
    internal static async Task<RunOutcome> RunAsync(string node, IAgentDriver driver, AgentSpec agent, RunRequest request, RunExecution run)
    {
        if (!driver.IsCloud && Directory.Exists(request.WorkingDirectory))
        {
            agent = await Projects.GitPublication.PrepareAsync(agent, request.WorkingDirectory, run.Stopping).ConfigureAwait(false);
        }

        var access = new SecretAccess(node, run.ToolOwner, request, TimeProvider.System);
        SecretShield? shield;
        try
        {
            shield = await access.OpenAsync(driver.IsCloud, run.ApproveAsync, SecretResolver.ResolveAsync, run.Stopping).ConfigureAwait(false);
        }
        catch (InvalidOperationException error)
        {
            return new(RunFailure.CredentialRefused, error.Message, 0);
        }

        if (shield is null)
        {
            return await SharedMemoryTurn.RunAsync(driver, agent, request, run).ConfigureAwait(false);
        }

        using var end = CancellationTokenSource.CreateLinkedTokenSource(run.Stopping);
        var watcher = WatchAsync(access, run, end.Token);
        try
        {
            var outcome = await SharedMemoryTurn.RunAsync(driver, agent with { Shield = shield }, request, run).ConfigureAwait(false);
            return outcome with { Message = shield.Scrub(outcome.Message) };
        }
        finally
        {
            await end.CancelAsync().ConfigureAwait(false);
            await watcher.ConfigureAwait(false);
        }
    }

    /// <summary>Stops a provider if the owner removes a grant, unpairs or changes the approved version.</summary>
    /// <param name="access">The authorized references.</param>
    /// <param name="run">The active turn.</param>
    /// <param name="token">Watch lifetime.</param>
    /// <returns>The monitoring task.</returns>
    private static async Task WatchAsync(SecretAccess access, RunExecution run, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                access.RequireCurrent();
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // The provider finished or the task was stopped.
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            run.Stop(new(RunPhase.Failed, RunFailure.CredentialRefused, "Project secret permission expired or was revoked."));
        }
    }
}
