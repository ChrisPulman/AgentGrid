// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives.Disposables;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a host, its load and its nodes.</summary>
internal sealed class HostViewModel : ViewModel, IComputerLimits, IAsyncDisposable
{
    /// <summary>The bytes in a gigabyte.</summary>
    private const double Gigabyte = 1024 * 1024 * 1024;

    /// <summary>The percentage from which a computer counts as very busy.</summary>
    private const double Strained = 90;

    /// <summary>The processor load below which it no longer does. The gap keeps the display calm while the load goes up and down.</summary>
    private const double RelaxedProcessor = 80;

    /// <summary>The used memory below which it no longer does. Memory changes more slowly than the load.</summary>
    private const double RelaxedMemory = 85;

    /// <summary>The bytes below which a tenth of a gigabyte matters.</summary>
    private const double Few = 100 * Gigabyte;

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

    /// <summary>The folders of the host.</summary>
    private readonly NodeFolderViewModel _folders;

    /// <summary>The scheduled tasks that the host starts, or <see langword="null"/> until it has told them.</summary>
    private ScheduledTask[]? _agenda;

    /// <summary>The scheduled tasks that the host got last, or <see langword="null"/>.</summary>
    private byte[]? _shared;

    /// <summary>What the host says about itself.</summary>
    private NodeIdentity? _identity;

    /// <summary>The most access that is in force. The user may be choosing another one.</summary>
    private PermissionLevel _permission = PermissionLevel.Full;

    /// <summary>The access the user has chosen here last, or <see langword="null"/> before that.</summary>
    private PermissionLevel? _requested;

    /// <summary>Last confirmed values for fields left blank.</summary>
    private NodeLimits? _lastLimits;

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
        _link = new(saved.ToEndpoint(), Feed, TimeProvider.System, isLocal ? null : owner.Search);
        Network = new(_link, owner.Tailnet, () => Saved, Prefer, SetRelay);
        Cloud = new(() => Saved, owner.Wake);
        Missing = new(_link);
        _folders = new(_link);
        Update = new(_link, owner.Update);
        _subscriptions = new(
            _link.Identity.WitnessOn(sequencer).Subscribe(OnIdentity),
            _link.Limits.WitnessOn(sequencer).Subscribe(OnLimits),
            _link.Catalog.WitnessOn(sequencer).Subscribe(_ => OnCatalog()),
            _link.Status.WitnessOn(sequencer).Subscribe(status => OnStatus(status)),
            _link.Update.WitnessOn(sequencer).Subscribe(Update.ShowStatus),
            _link.Agenda.WitnessOn(sequencer).Subscribe(OnAgenda),
            _link.Link.WitnessOn(sequencer).Subscribe(OnLink));
        _link.Start();
    }

    /// <summary>Gets what the master remembers of the host.</summary>
    public SavedHost Saved { get; private set; }

    /// <summary>Gets a value indicating whether the host is this machine.</summary>
    public bool IsLocal { get; }

    /// <summary>Gets a value indicating whether the local host has confirmed write access.</summary>
    public bool AllowsLocalEdits { get; private set => Set(ref field, value); }

    /// <summary>Gets whether the local host confirmed full permission for reviewed project scripts.</summary>
    public bool AllowsWorktreeScripts => IsOnline && AllowsLocalEdits && _permission == PermissionLevel.Full;

    /// <summary>Gets a value indicating whether the host can be removed.</summary>
    public bool CanRemove => !IsLocal;

    /// <summary>Gets a value indicating whether the way to the host can be changed. The cloud only has one.</summary>
    public bool CanSwitch => !IsLocal && Saved.Cloud.Length == 0;

    /// <summary>Gets the connection.</summary>
    public NodeLink Link => _link;

    /// <summary>Gets the events of the host's tasks.</summary>
    public HostFeed Feed { get; }

    /// <summary>Gets the agents the host does not have.</summary>
    public MissingAgentsViewModel Missing { get; }

    /// <summary>Gets how this computer reaches the host.</summary>
    public HostNetworkViewModel Network { get; }

    /// <summary>Gets what brings the host back when it is in the cloud.</summary>
    public HostCloudViewModel Cloud { get; }

    /// <summary>Gets the update of the host.</summary>
    public HostUpdateViewModel Update { get; }

    /// <summary>Gets the host's nodes.</summary>
    public ObservableCollection<NodeViewModel> Nodes { get; } = [];

    /// <summary>Gets whether this host has a node enabled for work, including unavailable nodes.</summary>
    public bool HasEnabledNodes
    {
        get
        {
            foreach (var node in Nodes)
            {
                if (node.IsEnabledForWork)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Gets the host operating system.</summary>
    public string Platform => ExecutionPlatform.Resolve(_link.Platform);

    /// <summary>Gets whether the computer is cloud hosted.</summary>
    public bool IsHosted => Saved.Cloud.Length > 0;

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

    /// <summary>Gets the processor load in words.</summary>
    public string ProcessorText { get; private set => Set(ref field, value); } = "CPU";

    /// <summary>Gets the used memory in words.</summary>
    public string MemoryText { get; private set => Set(ref field, value); } = "Memory";

    /// <summary>Gets the current usage of the computer in words.</summary>
    public string LoadText { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether the processors have next to nothing left.</summary>
    public bool IsProcessorStrained { get; private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the memory is nearly used up.</summary>
    public bool IsMemoryStrained { get; private set => Set(ref field, value); }

    /// <summary>Gets whether the computer has room for the files of agents.</summary>
    public DiskState Disk
    {
        get;
        private set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(IsDiskLow));
            Raise(nameof(DiskTag));
            _owner.OnDiskChanged(this);
        }
    }

    /// <summary>Gets a value indicating whether the disk space runs out.</summary>
    public bool IsDiskLow => Disk != DiskState.Fine;

    /// <summary>Gets the warning about the disk in few words.</summary>
    public string DiskTag => Disk == DiskState.Full ? "No disk space" : "Low disk space";

    /// <summary>Gets the free disk space in words, or an empty string when the computer does not say.</summary>
    public string DiskText { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets what the low disk space means, or an empty string.</summary>
    public string DiskWarning { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether the computer is so busy that everything on it takes longer.</summary>
    public bool IsStrained { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets the most agents at a time.</summary>
    public decimal? MaxAgents { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the processor load above which no agent starts.</summary>
    public decimal? MaxProcessor { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the megabytes that stay free.</summary>
    public decimal? ReserveMemory { get; set => Set(ref field, value); }

    /// <inheritdoc/>
    public decimal? AgentMemory { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the most access.</summary>
    public PermissionLevel MaxPermission { get; set => Set(ref field, value); }

    /// <summary>Gets why the computer does not allow what the user has chosen, or an empty string.</summary>
    public string LimitNote { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether the host looks for agents.</summary>
    public bool IsSearching { get; private set => Set(ref field, value); }

    /// <summary>Gets what the last search for agents has found, or an empty string.</summary>
    public string SearchText { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether the host runs on this machine, also when it is not this computer's own.</summary>
    private bool IsHere => IsLocal || Saved.Address == Loopback;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        _subscriptions.Dispose();
        Update.Dispose();
        await _link.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Describes it for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => $"{Name}, {Summary}";

    /// <summary>Sends the limits to the host, which keeps the stricter of these and its owner's.</summary>
    internal void ApplyLimits()
    {
        if (_lastLimits is not { } limits)
        {
            return;
        }

        _requested = MaxPermission;
        _link.SetLimits(new(
            (int)(MaxAgents ?? limits.MaxAgents),
            (int)(MaxProcessor ?? limits.MaxCpuPercent),
            (int)(ReserveMemory ?? limits.ReserveMemoryMegabytes),
            (int)(AgentMemory ?? limits.AgentMemoryMegabytes),
            MaxPermission));
    }

    /// <summary>Lets the host look for agents again and shows what it finds.</summary>
    /// <returns>Whether the search succeeded or was queued on an older host.</returns>
    internal async Task<bool> RefreshAsync()
    {
        if (IsSearching)
        {
            return false;
        }

        (IsSearching, SearchText) = (true, "Looking for agents and asking each for its models…");
        try
        {
            await HostCalls.FindAgentsAsync(_link, CancellationToken.None);

            // On a busy computer the answer gets here before the list that came first.
            ShowAgents(_link.Agents);
            SearchText = DescribeSearch();
            return true;
        }
        catch (InvalidOperationException exception) when (exception.Message == HostCalls.UnknownCall)
        {
            // An older version looks as well, but does not say when it is done.
            var requested = _link.RefreshCatalog();
            SearchText = requested ? "The computer looks for agents now. New ones show up in the list of nodes." : "The computer was disconnected.";
            return requested;
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException)
        {
            SearchText = exception.Message;
            return false;
        }
        finally
        {
            IsSearching = false;
        }
    }

    /// <summary>Uses the address at which the host was found.</summary>
    /// <param name="address">The address.</param>
    /// <returns>What to say about it in a list of found computers, or <see langword="null"/> for this computer.</returns>
    internal string? Follow(string address)
    {
        if (!IsOnline && !IsLocal)
        {
            Reach(Saved with { LastAddress = address });
        }

        return IsLocal ? null : "In your grid";
    }

    /// <summary>Removes the host from the grid.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Remove() => _owner.Remove(this);

    /// <summary>Gives the host the tasks it starts at set times, unless it has them already.</summary>
    /// <param name="agenda">The tasks.</param>
    internal void Share(Agenda agenda)
    {
        // Without its agents, nobody knows yet who can lead here. The list of agents comes a moment after the connection.
        if (_agenda is null || Nodes.Count == 0 || (_agenda.Length == 0 && agenda.Tasks.Length == 0 && _shared is null))
        {
            return;
        }

        var content = JsonSerializer.SerializeToUtf8Bytes(agenda, ControlJsonContext.Default.Agenda);
        if (_shared is null || !_shared.AsSpan().SequenceEqual(content))
        {
            _shared = _link.SetAgenda(agenda) ? content : null;
        }
    }

    /// <summary>Describes the host for another host.</summary>
    /// <param name="target">The other host.</param>
    /// <returns>The host. It has no addresses when the other one cannot reach it.</returns>
    internal GridHost DescribeFor(HostViewModel target)
    {
        // The address the master uses is known to work, so it comes first. The one of this machine for itself leads elsewhere on every other machine.
        List<string> addresses = [];
        foreach (var address in Saved.ToEndpoint().With(_identity?.Addresses ?? []).Hosts)
        {
            if (address != Loopback || target.IsHere)
            {
                addresses.Add(address);
            }
        }

        return new(Saved.Id, Name, [.. addresses], Saved.Port, Saved.Fingerprint);
    }

    /// <summary>Describes another computer.</summary>
    /// <param name="pressure">What holds new agents back.</param>
    /// <param name="agents">The agents in words.</param>
    /// <param name="free">The free memory in words.</param>
    /// <returns>The words and their tone.</returns>
    private static (string Summary, Tone Tone) Describe(HostPressure pressure, string agents, string free) => pressure switch
    {
        HostPressure.Critical => ($"Out of memory, {free}", Tone.Bad),
        HostPressure.MemoryBound => ($"{agents}, limited by memory", Tone.Warning),
        HostPressure.ProcessorBound => ($"{agents}, limited by processor", Tone.Warning),
        _ => (agents, Tone.Good),
    };

    /// <summary>Describes a connection.</summary>
    /// <param name="link">Its state.</param>
    /// <returns>The words and their tone.</returns>
    private static (string Summary, Tone Tone) Describe(LinkStatus link) => link.State switch
    {
        LinkState.Online => ("Connected", Tone.Good),
        LinkState.Connecting => (string.IsNullOrEmpty(link.Reason) ? "Connecting…" : $"Offline: {link.Reason} Trying again…", Tone.Idle),
        LinkState.Refused => ($"Refused: {link.Reason}", Tone.Bad),
        LinkState.Outdated => ("Works with this version of AgentGrid again after its update.", Tone.Warning),
        _ => (string.IsNullOrEmpty(link.Reason) ? "Offline" : $"Offline: {link.Reason}", Tone.Idle),
    };

    /// <summary>Tries an address before the others from now on.</summary>
    /// <param name="address">The address, or an empty string for the one that worked last.</param>
    private void Prefer(string address)
    {
        // Without a wish, the local network comes first again.
        var local = address.Length > 0 ? string.Empty : Array.Find(Saved.Addresses, static item => !HostNetworkViewModel.IsPrivate(item)) ?? string.Empty;
        Reach(Saved with { Preferred = address, LastAddress = local.Length > 0 ? local : Saved.LastAddress });
        _link.Reconnect();
    }

    /// <summary>Retains the explicit fallback and rechecks the direct route.</summary>
    /// <param name="port">Local forwarded port, or zero to disable.</param>
    private void SetRelay(int port)
    {
        Reach(Saved with { RelayPort = port });
        _link.Reconnect();
    }

    /// <summary>Remembers how to reach the host and uses it from the next attempt on.</summary>
    /// <param name="saved">What to remember.</param>
    private void Reach(SavedHost saved)
    {
        Saved = saved;
        _owner.Save(saved);
        _link.Move(saved.ToEndpoint());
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
        Raise(nameof(Platform));
        foreach (var node in Nodes)
        {
            node.HostName = Name;
            node.RefreshPlatform();
        }

        // The next start begins with the address that works now. A host that accepts no others for a while still has its old ones later.
        var addresses = identity.Addresses.Length > 0 ? identity.Addresses : Saved.Addresses;
        var saved = Saved with { Addresses = addresses, LastAddress = _link.Host.Length > 0 ? _link.Host : Saved.LastAddress, Cloud = identity.Cloud };
        var isSame = saved.LastAddress == Saved.LastAddress && saved.Cloud == Saved.Cloud && saved.Addresses.AsSpan().SequenceEqual(Saved.Addresses);
        Saved = isSame ? Saved : saved;
        Raise(nameof(IsHosted));
        Place = $"{identity.Platform}, AgentGrid {identity.Version.Split('+')[0]}, {(Saved.LastAddress.Length > 0 ? Saved.LastAddress : Saved.Address)}:{Saved.Port}";
        if (!isSame)
        {
            _owner.Save(Saved);
        }
    }

    /// <summary>Shows the limits in force.</summary>
    /// <param name="limits">The limits.</param>
    private void OnLimits(NodeLimits? limits)
    {
        if (limits is null)
        {
            return;
        }

        _lastLimits = limits;
        MaxAgents = limits.MaxAgents;
        MaxProcessor = limits.MaxCpuPercent;
        ReserveMemory = limits.ReserveMemoryMegabytes;
        (MaxPermission, _permission) = (limits.MaxPermission, limits.MaxPermission);
        AllowsLocalEdits = IsLocal && _permission > PermissionLevel.ReadOnly;
        Raise(nameof(AllowsWorktreeScripts));
        foreach (var node in Nodes)
        {
            node.MaxPermission = _permission;
        }

        AgentMemory = limits.AgentMemoryMegabytes;
        LimitNote = _requested > _permission
            ? $"The owner of {Name} allows at most {_permission}. Choose more under This computer in the settings of AgentGrid on {Name}, or run \"agentgrid-node allow {_requested}\" there."
            : string.Empty;
    }

    /// <summary>Follows the list of the host's agents. It takes the newest list, because a search may have shown that one already.</summary>
    private void OnCatalog()
    {
        // A host also lists no agents for a moment after its start. Only the end of a search tells that there are none.
        if (_link.Agents is { Length: > 0 } agents)
        {
            ShowAgents(agents);
        }
    }

    /// <summary>Shows the host's agents as nodes.</summary>
    /// <param name="agents">The agents.</param>
    private void ShowAgents(AgentInstallation[] agents)
    {
        for (var index = Nodes.Count - 1; index >= 0; index--)
        {
            if (Array.Exists(agents, agent => agent.Id == Nodes[index].InstallationId))
            {
                continue;
            }

            Nodes[index].PropertyChanged -= OnNodePropertyChanged;
            Nodes.RemoveAt(index);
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
                var added = new NodeViewModel(Saved.Id, agent, _owner.FindSetup(Saved.Id, agent.Id), _owner.OnNodesChanged)
                {
                    HostName = Name,
                    Folders = _folders,
                    Link = _link,
                    MaxPermission = _permission,
                };
                added.PropertyChanged += OnNodePropertyChanged;
                Nodes.Add(added);
            }
            else
            {
                known.Update(agent);
            }
        }

        Raise(nameof(HasEnabledNodes));
        _owner.OnNodesChanged();
    }

    /// <summary>Refreshes grid visibility when settings enable or disable a node.</summary>
    /// <param name="sender">The node.</param>
    /// <param name="args">The changed property.</param>
    private void OnNodePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(NodeViewModel.IsEnabledForWork))
        {
            Raise(nameof(HasEnabledNodes));
        }
    }

    /// <summary>Describes what a search has found.</summary>
    /// <returns>The words.</returns>
    private string DescribeSearch()
    {
        var names = new List<string>(Nodes.Count);
        var ready = 0;
        foreach (var node in Nodes)
        {
            names.Add(node.Name);
            ready += node.IsReady ? 1 : 0;
        }

        var time = TimeProvider.System.GetLocalNow().ToString("t", CultureInfo.CurrentCulture);
        return names.Count == 0
            ? $"No agent found at {time}."
            : $"{names.Count} agent{(names.Count == 1 ? string.Empty : "s")} found at {time}, {ready} ready: {string.Join(", ", names)}.";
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
        (ProcessorText, MemoryText) = ($"CPU {Processor:0}%", $"Memory {Memory:0}%");
        ShowDisk(status.Disk);
        ShowStrain(status.Pressure);
        var free = $"{(status.AvailableMemory / Gigabyte).ToString("0.0", CultureInfo.CurrentCulture)} GB free";
        var waiting = status.Queued > 0 ? $", {status.Queued} waiting" : string.Empty;

        // An older node does not say how many agents it takes, and holds everything back.
        (Summary, Tone) = IsLocal && status.MaxAgents > 0
            ? DescribeOwn(status, $"{status.Running} of {Math.Max(status.Capacity, status.MaxAgents)} agents{waiting}, {free}")
            : Describe(status.Pressure, $"{status.Running} of {status.Capacity} agents{waiting}, {free}", free);
        Tone = Disk switch
        {
            DiskState.Full => Tone.Bad,
            DiskState.Low => Tone.Warning,
            _ => Tone,
        };
    }

    /// <summary>Shows whether the computer is very busy.</summary>
    /// <param name="pressure">What the host says about it.</param>
    private void ShowStrain(HostPressure pressure)
    {
        IsProcessorStrained = Processor >= (IsProcessorStrained ? RelaxedProcessor : Strained);
        IsMemoryStrained = Memory >= (IsMemoryStrained ? RelaxedMemory : Strained);
        IsStrained = IsProcessorStrained || IsMemoryStrained || pressure == HostPressure.Critical;
    }

    /// <summary>Shows the free disk space and the load in one line.</summary>
    /// <param name="disk">The drive with the least room.</param>
    private void ShowDisk(DiskSpace disk)
    {
        var free = $"{(disk.Free / Gigabyte).ToString(disk.Free < Few ? "0.0" : "0", CultureInfo.CurrentCulture)} GB";
        DiskText = disk.Total > 0 ? $"Disk {free} free" : string.Empty;
        LoadText = disk.Total > 0 ? $"{ProcessorText}, {MemoryText}, {DiskText}" : $"{ProcessorText}, {MemoryText}";
        DiskWarning = disk.State switch
        {
            DiskState.Full => $"Only {free} of disk space are left, so no agent works on {Name}. Its work goes to another computer, or waits until there is room.",
            DiskState.Low => $"Only {free} of disk space are left on {Name}. Make room before its agents have to stop.",
            _ => string.Empty,
        };
        Disk = disk.State;
    }

    /// <summary>Explains when local tasks are waiting for host capacity.</summary>
    /// <param name="status">The load.</param>
    /// <param name="agents">The agents in words.</param>
    /// <returns>The words and their tone.</returns>
    private (string Summary, Tone Tone) DescribeOwn(in NodeStatus status, string agents)
    {
        if (!IsStrained)
        {
            return (agents, Tone.Good);
        }

        return (status.Running >= status.Capacity ? $"{agents}. Tasks wait for capacity." : agents, Tone.Warning);
    }

    /// <summary>Takes the scheduled tasks that the host starts.</summary>
    /// <param name="tasks">The tasks, or <see langword="null"/> until the host has told them.</param>
    private void OnAgenda(ScheduledTask[]? tasks)
    {
        var isFirst = _agenda is null;
        _agenda = tasks;
        if (tasks is null)
        {
            _shared = null;
            return;
        }

        _owner.OnAgenda(this, tasks, isFirst);
    }

    /// <summary>Shows the state of the connection.</summary>
    /// <param name="link">The state.</param>
    private void OnLink(LinkStatus link)
    {
        IsOnline = link.State == LinkState.Online;
        Raise(nameof(AllowsWorktreeScripts));
        (IsProcessorStrained, IsMemoryStrained, IsStrained) = (IsProcessorStrained && IsOnline, IsMemoryStrained && IsOnline, IsStrained && IsOnline);
        (Summary, Tone) = Describe(link);
        Cloud.Show(IsOnline);
        Summary = Cloud.Describe(link, Summary);
        Network.Show(_link.Host, IsOnline, _link.Relayed);
        foreach (var node in Nodes)
        {
            node.ShowState(IsOnline);
        }

        if (link.State is LinkState.Online or LinkState.Outdated)
        {
            _owner.CheckVersion(this, _identity?.Version ?? string.Empty);
        }
        else
        {
            Update.Disconnect();
        }

        if (IsOnline)
        {
            _owner.OnHostOnline();
        }
    }
}
