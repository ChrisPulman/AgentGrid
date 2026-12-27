// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Updates;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Drivers;

/// <summary>Installs newer versions of agents, because a person asked for it. Their settings and sign-in stay.</summary>
/// <param name="installer">Installs agents. Only one of the two works at a time.</param>
/// <param name="settings">The owner's settings.</param>
/// <param name="drivers">The supported products.</param>
/// <param name="packaging">Gets the programs of agents.</param>
/// <param name="hold">Keeps agents from work, or lets them work again. Returns whether none of them is at work.</param>
internal sealed class AgentUpdater(
    AgentInstaller installer,
    OwnerSettings settings,
    IAgentDriver[] drivers,
    AgentPackaging packaging,
    Func<string[], bool, bool> hold)
{
    /// <summary>Gets what installs agents.</summary>
    public AgentInstaller Installer => installer;

    /// <summary>Updates an agent for a master.</summary>
    /// <param name="id">The agent.</param>
    /// <param name="cancellationToken">Stops the updater.</param>
    /// <returns>How it went, in words.</returns>
    /// <exception cref="InvalidOperationException">The owner does not allow it, or the agent cannot be updated here.</exception>
    internal Task<string> UpdateForMasterAsync(string id, CancellationToken cancellationToken)
    {
        installer.CheckOwner();
        return UpdateAsync(id, cancellationToken);
    }

    /// <summary>Updates an agent.</summary>
    /// <param name="id">The agent.</param>
    /// <param name="cancellationToken">Stops the updater.</param>
    /// <returns>How it went, in words.</returns>
    /// <exception cref="InvalidOperationException">The agent is at work, or it cannot be updated here.</exception>
    internal async Task<string> UpdateAsync(string id, CancellationToken cancellationToken)
    {
        using var turn = await installer.TakeTurnAsync(cancellationToken).ConfigureAwait(false);
        var agents = AgentLocator.FindAll(settings.Current, drivers);
        var agent = agents.Find(item => item.Id == id) ?? throw new InvalidOperationException("This agent is no longer on that computer.");

        // Several accounts can share one program.
        var path = AgentLocator.Resolve(agent.Path);
        string[] ids = [.. agents.FindAll(item => AgentLocator.Resolve(item.Path) == path).ConvertAll(static item => item.Id)];
        if (!hold(ids, arg2: true))
        {
            throw new InvalidOperationException($"{agent.Name} is at work on that computer. Update it when its tasks have ended.");
        }

        try
        {
            return await RunAsync(agent, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = hold(ids, arg2: false);
        }
    }

    /// <summary>Finds the newest version, installs it and checks that it is there.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the updater.</param>
    /// <returns>How it went, in words.</returns>
    /// <exception cref="InvalidOperationException">AgentGrid cannot update the agent.</exception>
    /// <exception cref="IOException">The updater did not change the version.</exception>
    private async Task<string> RunAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        var before = await packaging.ReadVersion(agent, cancellationToken).ConfigureAwait(false);
        var update = packaging.FindUpdate is { } find ? await find(agent, before, cancellationToken).ConfigureAwait(false) : AgentUpdate.None;
        if (update.Version.Length == 0)
        {
            return $"No newer version than {before} was found for {agent.Name}.";
        }

        if (update.Program.Length == 0)
        {
            throw new InvalidOperationException($"AgentGrid cannot update {agent.Name} on that computer. Update it there in the way it was installed.");
        }

        var words = await packaging.RunUpdate(agent, update, cancellationToken).ConfigureAwait(false);
        var after = await packaging.ReadVersion(agent, cancellationToken).ConfigureAwait(false);
        return ReleaseVersion.IsNewer(after, before)
            ? $"{agent.Name} was updated from {before} to {after}."
            : throw new IOException($"The updater has finished, but {agent.Name} still has version {before}. {words}");
    }
}
