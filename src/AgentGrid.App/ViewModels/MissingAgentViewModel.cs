// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows an agent that a host did not have when the list was opened, and how its installation goes.</summary>
/// <param name="offer">The agent.</param>
/// <param name="owner">The list.</param>
internal sealed class MissingAgentViewModel(AgentOffer offer, MissingAgentsViewModel owner) : ViewModel
{
    /// <summary>Gets the product.</summary>
    public AgentKind Kind => offer.Kind;

    /// <summary>Gets the name.</summary>
    public string Name => offer.Name;

    /// <summary>Gets a value indicating whether the host can install it and nobody has asked for that yet.</summary>
    public bool CanInstall => offer.CanInstall && !IsBusy && !IsInstalled;

    /// <summary>Gets a value indicating whether it is being installed or waits for its turn.</summary>
    public bool IsBusy
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanInstall));
            }
        }
    }

    /// <summary>Gets a value indicating whether it was installed just now.</summary>
    public bool IsInstalled
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanInstall));
            }
        }
    }

    /// <summary>Gets a value indicating whether the last attempt did not work.</summary>
    public bool HasFailed { get; private set => Set(ref field, value); }

    /// <summary>Gets a word for how far the installation is, or an empty string when there is none.</summary>
    public string State { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets what the button does.</summary>
    public string Action => HasFailed ? "Try again" : "Install";

    /// <summary>Gets where the agent comes from, how far the installation is, or how it went.</summary>
    public string Detail
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = offer.CanInstall ? $"Uses its maker's own installer: {offer.Page}" : $"No installer for this system. See {offer.Page}";

    /// <summary>Installs the agent.</summary>
    /// <returns>A task that ends with the installation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InstallAsync() => owner.InstallAsync(this);

    /// <summary>Shows that another agent is installed first.</summary>
    internal void ShowWaiting()
    {
        (IsBusy, HasFailed) = (true, false);
        Raise(nameof(Action));
        State = "Waiting";
        Detail = "Waiting for the installation before this one…";
    }

    /// <summary>Shows how long the installer has been at work.</summary>
    /// <param name="time">The time.</param>
    internal void ShowProgress(TimeSpan time)
    {
        (IsBusy, HasFailed) = (true, false);
        Raise(nameof(Action));
        State = "Installing";
        Detail = $"Installing for {time.ToString(@"m\:ss", CultureInfo.InvariantCulture)}. This can take a few minutes, and you can go on working.";
    }

    /// <summary>Shows how it went.</summary>
    /// <param name="isInstalled">Whether the agent is there.</param>
    /// <param name="text">What is left to do, or what went wrong.</param>
    internal void ShowResult(bool isInstalled, string text)
    {
        (IsBusy, IsInstalled, HasFailed) = (false, isInstalled, !isInstalled);
        Raise(nameof(Action));
        State = isInstalled ? "Installed" : "Not installed";
        Detail = text;
    }
}
