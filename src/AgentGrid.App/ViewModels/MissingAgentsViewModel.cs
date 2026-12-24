// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Installs known agents that a host does not have.</summary>
/// <param name="link">The host.</param>
internal sealed class MissingAgentsViewModel(NodeLink link) : ViewModel
{
    /// <summary>How often the time of an installation is shown.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>The installation that was asked for last. The next one waits for it.</summary>
    private Task _last = Task.CompletedTask;

    /// <summary>Gets the agents.</summary>
    public ObservableCollection<MissingAgentViewModel> Items { get; } = [];

    /// <summary>Gets a value indicating whether the list is shown.</summary>
    public bool IsOpen
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Gets why the list cannot be shown.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets or sets what to do when an agent was installed.</summary>
    internal Action OnInstalled { get; set; } = static () => { };

    /// <summary>Shows the list, or hides it. Installations go on either way.</summary>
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

    /// <summary>Installs an agent after the ones that were asked for before it.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>A task that ends with the installation.</returns>
    internal Task InstallAsync(MissingAgentViewModel agent)
    {
        if (!agent.CanInstall)
        {
            return Task.CompletedTask;
        }

        _last = RunAsync(agent, _last);
        return _last;
    }

    /// <summary>Installs an agent and shows how it goes.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="before">The installation before it, which never fails.</param>
    /// <returns>A task that ends with the installation.</returns>
    private async Task RunAsync(MissingAgentViewModel agent, Task before)
    {
        if (!before.IsCompleted)
        {
            agent.ShowWaiting();
            await before;
        }

        var start = Stopwatch.GetTimestamp();
        var wasAsked = false;
        try
        {
            var work = HostCalls.InstallAsync(link, agent.Kind, CancellationToken.None);
            while (!work.IsCompleted)
            {
                wasAsked = true;
                agent.ShowProgress(Stopwatch.GetElapsedTime(start));
                _ = await Task.WhenAny(work, Task.Delay(Interval));
            }

            ShowInstalled(agent, await work);
        }
        catch (InvalidOperationException exception) when (exception is not ObjectDisposedException)
        {
            // An earlier installation may have ended after the connection was lost.
            if (await IsThereAsync(agent.Kind))
            {
                ShowInstalled(agent, $"{exception.Message} Sign in to it once on that computer.");
                return;
            }

            agent.ShowResult(isInstalled: false, exception.Message);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            agent.ShowResult(isInstalled: false, wasAsked ? $"{exception.Message} The installer may still be at work there." : exception.Message);
        }
    }

    /// <summary>Shows that an agent is there. It stays in the list, because its row says what is left to do.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="text">What is left to do.</param>
    private void ShowInstalled(MissingAgentViewModel agent, string text)
    {
        agent.ShowResult(isInstalled: true, text);
        _ = link.RefreshCatalog();
        OnInstalled();
    }

    /// <summary>Asks the host whether it has an agent now.</summary>
    /// <param name="kind">The agent.</param>
    /// <returns>Whether it has it. A host that does not answer does not have it.</returns>
    private async Task<bool> IsThereAsync(AgentKind kind)
    {
        try
        {
            var offers = await HostCalls.ListOffersAsync(link, CancellationToken.None);
            return !Array.Exists(offers, offer => offer.Kind == kind);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            Debug.WriteLine(exception.Message);
            return false;
        }
    }

    /// <summary>Asks the host what is missing.</summary>
    /// <returns>A task that ends when the list is new.</returns>
    private async Task LoadAsync()
    {
        var offers = await HostCalls.ListOffersAsync(link, CancellationToken.None);
        List<MissingAgentViewModel> known = [.. Items];
        Items.Clear();
        foreach (var offer in offers)
        {
            var index = known.FindIndex(item => item.Kind == offer.Kind && (item.IsBusy || item.HasFailed));
            Items.Add(index < 0 ? new(offer, this) : known[index]);
        }

        // The host does not offer these any more, but the user has not seen how they went.
        foreach (var item in known)
        {
            if ((item.IsBusy || item.IsInstalled) && !Array.Exists(offers, offer => offer.Kind == item.Kind))
            {
                Items.Add(item);
            }
        }
    }
}
