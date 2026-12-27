// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Engine.Network;

namespace AgentGrid.App.ViewModels;

/// <summary>Adds a computer in the cloud of an agent's maker.</summary>
/// <param name="tailnet">The private network of this computer.</param>
internal sealed class CloudSetupViewModel(ITailnet tailnet) : ViewModel
{
    /// <summary>The identifier of the new node.</summary>
    private Guid _id = Guid.NewGuid();

    /// <summary>Gets Tailscale on this computer, without which it does not reach the cloud.</summary>
    public TailnetViewModel Network { get; } = new(tailnet, TailnetViewModel.ThisComputer, OperatingSystem.IsLinux);

    /// <summary>Gets a value indicating whether the steps are shown.</summary>
    public bool IsOpen { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); }

    /// <summary>Gets or sets the name of the new node.</summary>
    public string? Name
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Task));
            }
        }
    } = "Cloud";

    /// <summary>Gets the task for the agent in the cloud.</summary>
    public string Task => CloudSession.WriteTask(CloudSession.WriteCommand(_id, Name ?? string.Empty));

    /// <summary>Shows or hides the steps. Each time is for another node.</summary>
    /// <returns>A task that ends when the state of the network is known.</returns>
    internal async Task ToggleAsync()
    {
        IsOpen = !IsOpen;
        if (!IsOpen)
        {
            Network.Reset();
            return;
        }

        _id = Guid.NewGuid();
        Raise(nameof(Task));
        await Network.CheckAsync();
    }
}
