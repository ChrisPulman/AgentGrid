// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;

namespace AgentGrid.App.ViewModels;

/// <summary>Installs known agents that a host does not have.</summary>
/// <param name="link">The host.</param>
internal sealed class MissingAgentsViewModel(NodeLink link) : ViewModel
{
    /// <summary>Gets the agents.</summary>
    public ObservableCollection<MissingAgentViewModel> Items { get; } = [];

    /// <summary>Gets a value indicating whether the list is shown.</summary>
    public bool IsOpen
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Gets a value indicating whether nothing is being installed.</summary>
    public bool IsReady { get; private set => Set(ref field, value); } = true;

    /// <summary>Gets what happens, or what is left to do.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Shows the list, or hides it.</summary>
    /// <returns>A task that ends when the host has answered.</returns>
    internal async Task ToggleAsync()
    {
        if (IsOpen)
        {
            IsOpen = false;
            return;
        }

        Message = string.Empty;
        try
        {
            await LoadAsync();
            IsOpen = true;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            Message = exception.Message;
        }
    }

    /// <summary>Installs an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>A task that ends with the installation.</returns>
    internal async Task InstallAsync(MissingAgentViewModel agent)
    {
        IsReady = false;
        Message = $"Installing {agent.Name}. This can take a few minutes…";
        try
        {
            Message = await HostCalls.InstallAsync(link, agent.Kind, CancellationToken.None);
            _ = link.RefreshCatalog();
            await LoadAsync();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            Message = exception.Message;
        }
        finally
        {
            IsReady = true;
        }
    }

    /// <summary>Asks the host what is missing.</summary>
    /// <returns>A task that ends when the list is new.</returns>
    private async Task LoadAsync()
    {
        var offers = await HostCalls.ListOffersAsync(link, CancellationToken.None);
        Items.Clear();
        foreach (var offer in offers)
        {
            Items.Add(new(offer, this));
        }
    }
}
