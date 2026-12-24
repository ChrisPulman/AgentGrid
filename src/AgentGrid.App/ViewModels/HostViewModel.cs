// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a host, its load and its nodes.</summary>
internal sealed class HostViewModel : ViewModel, IAsyncDisposable
{
    /// <summary>The bytes in a gigabyte.</summary>
    private const double Gigabyte = 1024 * 1024 * 1024;

    /// <summary>The value of a full bar.</summary>
    private const double Full = 100;

    /// <summary>The address of this machine for itself. It also works for hosts that share one machine.</summary>
    private const string Loopback = "127.0.0.1";

    /// <summary>The connection.</summary>
    private readonly NodeLink _link;

    /// <summary>The master.</summary>
    private readonly IHostOwner _owner;

    /// <summary>The subscriptions to the connection.</summary>
    private readonly MultipleDisposable _subscriptions;

    /// <summary>What the host says about itself.</summary>
    private NodeIdentity? _identity;

    /// <summary>Initializes a new instance of the <see cref="HostViewModel"/> class.</summary>
    /// <param name="saved">The host.</param>
    /// <param name="isLocal">Whether the host is this machine.</param>
    /// <param name="inbox">Collects the events of tasks.</param>
    /// <param name="sequencer">Runs work on the user interface's thread.</param>
    /// <param name="owner">The master.</param>
    public HostViewModel(SavedHost saved, bool isLocal, Inbox inbox, ISequencer sequencer, IHostOwner owner)
    {
        Saved = saved;
        IsLocal = isLocal;
        Name = saved.Name;
        _owner = owner;
        Feed = new(saved.Id, inbox);
        _link = new(saved.ToEndpoint(), Feed, TimeProvider.System);
        Missing = new(_link);
        _subscriptions = new(
            _link.Identity.WitnessOn(sequencer).Subscribe(OnIdentity),
            _link.Limits.WitnessOn(sequencer).Subscribe(OnLimits),
            _link.Catalog.WitnessOn(sequencer).Subscribe(OnCatalog),
            _link.Status.WitnessOn(sequencer).Subscribe(status => OnStatus(status)),
            _link.Link.WitnessOn(sequencer).Subscribe(OnLink));
        _link.Start();
    }

    /// <summary>Gets what the master remembers of the host.</summary>
    public SavedHost Saved { get; private set; }

    /// <summary>Gets a value indicating whether the host is this machine.</summary>
    public bool IsLocal { get; }

    /// <summary>Gets a value indicating whether the host can be removed.</summary>
    public bool CanRemove => !IsLocal;

    /// <summary>Gets the connection.</summary>
    public NodeLink Link => _link;

    /// <summary>Gets the events of the host's tasks.</summary>
    public HostFeed Feed { get; }

    /// <summary>Gets the agents the host does not have.</summary>
    public MissingAgentsViewModel Missing { get; }

    /// <summary>Gets the host's nodes.</summary>
    public ObservableCollection<NodeViewModel> Nodes { get; } = [];

    /// <summary>Gets the host's name.</summary>
    public string Name { get; private set => Set(ref field, value); }

    /// <summary>Gets the platform and version.</summary>
    public string Place { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the state of the connection or the load in words.</summary>
    public string Summary { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the color of the state.</summary>
    public Tone Tone { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the host is connected.</summary>
    public bool IsOnline { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether agents work or wait on the host.</summary>
    public bool IsBusy { get; private set => Set(ref field, value); }

    /// <summary>Gets the processor load in percent.</summary>
    public double Processor { get; private set => Set(ref field, value); }

    /// <summary>Gets the used memory in percent.</summary>
    public double Memory { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets the most agents at a time.</summary>
    public decimal? MaxAgents { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the processor load above which no agent starts.</summary>
    public decimal? MaxProcessor { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the megabytes that stay free.</summary>
    public decimal? ReserveMemory { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the most access.</summary>
    public PermissionLevel MaxPermission { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the memory set aside for each agent.</summary>
    private int AgentMemory { get; set; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _subscriptions.Dispose();
        await _link.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Sends the limits to the host, which keeps the stricter of these and its owner's.</summary>
    internal void ApplyLimits()
    {
        const decimal DefaultLoad = 90;
        _link.SetLimits(new((int)(MaxAgents ?? 1), (int)(MaxProcessor ?? DefaultLoad), (int)(ReserveMemory ?? 0), AgentMemory, MaxPermission));
    }

    /// <summary>Asks the host to look for agents again.</summary>
    internal void Refresh() => _ = _link.RefreshCatalog();

    /// <summary>Removes the host from the grid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Remove() => _owner.Remove(this);

    /// <summary>Describes the host for the other hosts.</summary>
    /// <returns>The host.</returns>
    internal GridHost ToGridHost()
    {
        // The address the master uses is known to work, so it comes first.
        List<string> addresses = [.. _identity?.Addresses ?? []];
        if (!addresses.Contains(Saved.Address))
        {
            addresses.Insert(Saved.Address == Loopback ? addresses.Count : 0, Saved.Address);
        }

        return new(Saved.Id, Name, [.. addresses], Saved.Port, Saved.Fingerprint);
    }

    /// <summary>Shows who the host is.</summary>
    /// <param name="identity">The host's identity.</param>
    private void OnIdentity(NodeIdentity? identity)
    {
        if (identity is null)
        {
            return;
        }

        _identity = identity;
        Name = identity.Name;
        Place = $"{identity.Platform}, AgentGrid {identity.Version.Split('+')[0]}, {Saved.Address}:{Saved.Port}";
        foreach (var node in Nodes)
        {
            node.HostName = Name;
        }

        if (Saved.Addresses.AsSpan().SequenceEqual(identity.Addresses))
        {
            return;
        }

        Saved = Saved with { Addresses = identity.Addresses };
        _owner.Save(Saved);
    }

    /// <summary>Shows the limits in force.</summary>
    /// <param name="limits">The limits.</param>
    private void OnLimits(NodeLimits? limits)
    {
        if (limits is null)
        {
            return;
        }

        MaxAgents = limits.MaxAgents;
        MaxProcessor = limits.MaxCpuPercent;
        ReserveMemory = limits.ReserveMemoryMegabytes;
        MaxPermission = limits.MaxPermission;
        AgentMemory = limits.AgentMemoryMegabytes;
    }

    /// <summary>Shows the host's agents as nodes.</summary>
    /// <param name="agents">The agents.</param>
    private void OnCatalog(AgentInstallation[] agents)
    {
        if (agents.Length == 0)
        {
            return;
        }

        for (var index = Nodes.Count - 1; index >= 0; index--)
        {
            if (!Array.Exists(agents, agent => agent.Id == Nodes[index].InstallationId))
            {
                Nodes.RemoveAt(index);
            }
        }

        foreach (var agent in agents)
        {
            NodeViewModel? known = null;
            foreach (var node in Nodes)
            {
                known = node.InstallationId == agent.Id ? node : known;
            }

            if (known is null)
            {
                Nodes.Add(new(Saved.Id, agent, _owner.FindSetup(Saved.Id, agent.Id), _owner.OnNodesChanged) { HostName = Name });
            }
            else
            {
                known.Update(agent);
            }
        }

        _owner.OnNodesChanged();
    }

    /// <summary>Shows the load.</summary>
    /// <param name="status">The load.</param>
    private void OnStatus(in NodeStatus status)
    {
        if (status.TotalMemory == 0 || !IsOnline)
        {
            return;
        }

        IsBusy = status.Running + status.Queued > 0;
        Processor = status.CpuPercent;
        Memory = Full - (Full * status.AvailableMemory / status.TotalMemory);
        var free = (status.AvailableMemory / Gigabyte).ToString("0.0", CultureInfo.CurrentCulture);
        var waiting = status.Queued > 0 ? $", {status.Queued} waiting" : string.Empty;
        Summary = status.Pressure switch
        {
            HostPressure.Critical => $"Out of memory, {free} GB free",
            HostPressure.MemoryBound => $"{status.Running} of {status.Capacity} agents{waiting}, limited by memory",
            HostPressure.ProcessorBound => $"{status.Running} of {status.Capacity} agents{waiting}, limited by processor",
            _ => $"{status.Running} of {status.Capacity} agents{waiting}, {free} GB free",
        };
        Tone = status.Pressure switch
        {
            HostPressure.Critical => Tone.Bad,
            HostPressure.Calm => Tone.Good,
            _ => Tone.Warning,
        };
    }

    /// <summary>Shows the state of the connection.</summary>
    /// <param name="link">The state.</param>
    private void OnLink(LinkStatus link)
    {
        IsOnline = link.State == LinkState.Online;
        (Summary, Tone) = link.State switch
        {
            LinkState.Online => ("Connected", Tone.Good),
            LinkState.Connecting => ("Connecting…", Tone.Idle),
            LinkState.Refused => ($"Refused: {link.Reason}", Tone.Bad),
            _ => (string.IsNullOrEmpty(link.Reason) ? "Offline" : $"Offline: {link.Reason}", Tone.Idle),
        };
        foreach (var node in Nodes)
        {
            node.ShowState(IsOnline);
        }

        if (IsOnline)
        {
            _owner.OnHostOnline();
        }
    }
}
