// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows an agent that a host does not have.</summary>
/// <param name="offer">The agent.</param>
/// <param name="owner">The list.</param>
internal sealed class MissingAgentViewModel(AgentOffer offer, MissingAgentsViewModel owner)
{
    /// <summary>Gets the product.</summary>
    public AgentKind Kind => offer.Kind;

    /// <summary>Gets the name.</summary>
    public string Name => offer.Name;

    /// <summary>Gets a value indicating whether the host can install it.</summary>
    public bool CanInstall => offer.CanInstall;

    /// <summary>Gets where the agent comes from.</summary>
    public string Detail => offer.CanInstall ? $"Uses its maker's own installer: {offer.Page}" : $"No installer for this system. See {offer.Page}";

    /// <summary>Installs the agent.</summary>
    /// <returns>A task that ends with the installation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InstallAsync() => owner.InstallAsync(this);
}
