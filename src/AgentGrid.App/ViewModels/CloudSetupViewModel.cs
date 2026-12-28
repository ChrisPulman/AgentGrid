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

    /// <summary>Gets whether the local Codex configuration is available.</summary>
    public bool CanConfigureCodex => ConfigureCodex is not null;

    /// <summary>Gets the hosted job form, available with a local node.</summary>
    public CodexCloudSetupViewModel? Codex { get; internal set; }

    /// <summary>Gets the Tailscale connection for independently paired hosts.</summary>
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

    /// <summary>Gets the local node settings navigation callback.</summary>
    internal Action? ConfigureCodex { get; init; }

    /// <summary>Opens the local Codex profile form without running a cloud job.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ShowCodex() => ConfigureCodex?.Invoke();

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
