// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Drivers;

/// <summary>Installs agents that are missing on this machine. An agent that is there is not touched.</summary>
/// <param name="settings">The owner's settings.</param>
/// <param name="drivers">The supported products.</param>
/// <param name="install">Runs an installer.</param>
internal sealed class AgentInstaller(
    OwnerSettings settings,
    IAgentDriver[] drivers,
    Func<AgentPackage, CancellationToken, Task> install) : IDisposable
{
    /// <summary>Allows one installation at a time, because package managers do not like company.</summary>
    private readonly SemaphoreSlim _turn = new(1, 1);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _turn.Dispose();

    /// <summary>Lists the known agents that are missing.</summary>
    /// <param name="settings">The owner's settings.</param>
    /// <param name="drivers">The supported products.</param>
    /// <returns>The agents, the ones that can be installed first.</returns>
    internal static AgentOffer[] FindMissing(NodeSettings settings, IAgentDriver[] drivers)
    {
        var installed = AgentLocator.FindAll(settings, drivers);
        var offers = new List<AgentOffer>();
        var others = new List<AgentOffer>();
        foreach (var package in AgentPackages.All)
        {
            if (!installed.Exists(agent => agent.Kind == package.Kind && agent.Cloud.Length == 0))
            {
                (package.CanInstall ? offers : others).Add(new(package.Kind, package.Name, package.CanInstall, package.Page));
            }
        }

        return [.. offers, .. others];
    }

    /// <summary>Waits until no other installation is at work.</summary>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>What ends the turn.</returns>
    internal async Task<IDisposable> TakeTurnAsync(CancellationToken cancellationToken)
    {
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Turn(_turn);
    }

    /// <summary>Lists what masters may install.</summary>
    /// <returns>The agents.</returns>
    /// <exception cref="InvalidOperationException">The owner does not allow it.</exception>
    internal AgentOffer[] ListForMasters()
    {
        CheckOwner();
        return FindMissing(settings.Current, drivers);
    }

    /// <summary>Installs an agent for a master.</summary>
    /// <param name="kind">The agent product.</param>
    /// <param name="cancellationToken">Stops the installer.</param>
    /// <returns>What is left to do, in words.</returns>
    /// <exception cref="InvalidOperationException">The owner does not allow it, or the agent cannot be installed here.</exception>
    internal Task<string> InstallForMasterAsync(AgentKind kind, CancellationToken cancellationToken)
    {
        CheckOwner();
        return InstallAsync(kind, cancellationToken);
    }

    /// <summary>Installs an agent.</summary>
    /// <param name="kind">The agent product.</param>
    /// <param name="cancellationToken">Stops the installer.</param>
    /// <returns>What is left to do, in words.</returns>
    /// <exception cref="InvalidOperationException">The agent is already there, or this system has no installer for it.</exception>
    internal async Task<string> InstallAsync(AgentKind kind, CancellationToken cancellationToken)
    {
        using var turn = await TakeTurnAsync(cancellationToken).ConfigureAwait(false);
        var offer = Array.Find(FindMissing(settings.Current, drivers), item => item.Kind == kind)
            ?? throw new InvalidOperationException("This agent is already installed, or AgentGrid does not know it. Only an update changes an installed agent.");
        if (!offer.CanInstall)
        {
            throw new InvalidOperationException($"{offer.Name} has no installer for this system. See {offer.Page}");
        }

        var package = AgentPackages.Find(kind)!;
        await install(package, cancellationToken).ConfigureAwait(false);
        return AgentLocator.FindAll(settings.Current, drivers).Exists(agent => agent.Kind == kind)
            ? $"{package.Name} is installed. Sign in to it once on that computer: open a terminal and run: {package.SignIn}"
            : $"The installer of {package.Name} has finished, but the program is not in a usual place. Open a new terminal there, find it, and add it with agentgrid-node agent add.";
    }

    /// <summary>Checks whether the owner lets masters install and update agents.</summary>
    /// <exception cref="InvalidOperationException">The owner does not.</exception>
    internal void CheckOwner()
    {
        if (!settings.Current.AllowsInstalls)
        {
            throw new InvalidOperationException("The owner of this computer does not let masters install or update agents.");
        }
    }

    /// <summary>Lets the next installation begin when it is disposed.</summary>
    /// <param name="turn">Who waits.</param>
    private sealed class Turn(SemaphoreSlim turn) : IDisposable
    {
        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Dispose() => turn.Release();
    }
}
