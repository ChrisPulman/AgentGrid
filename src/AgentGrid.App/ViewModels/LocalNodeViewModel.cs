// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Edits the settings that belong to the owner of this computer.</summary>
/// <param name="store">The node's folder.</param>
/// <param name="onSaved">Called when the settings are saved.</param>
internal sealed class LocalNodeViewModel(NodeStore store, Action onSaved) : ViewModel, IComputerLimits
{
    /// <summary>Gets or sets the name of this computer.</summary>
    public string? Name { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the folder that agents use without a project.</summary>
    public string? Folder { get; set => Set(ref field, value); }

    /// <summary>Gets or sets a value indicating whether other computers may connect.</summary>
    public bool IsShared { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the port.</summary>
    public decimal? Port { get; set => Set(ref field, value); }

    /// <summary>Gets or sets how many agents may run at the same time.</summary>
    public decimal? MaxAgents { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the processor load above which no agent starts.</summary>
    public decimal? MaxProcessor { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the memory that stays free, in megabytes.</summary>
    public decimal? ReserveMemory { get; set => Set(ref field, value); }

    /// <inheritdoc/>
    public decimal? AgentMemory { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the most access a master may ask for.</summary>
    public PermissionLevel MaxPermission { get; set => Set(ref field, value); }

    /// <summary>Gets or sets when this computer must not sleep. The number is the place of the choice in the list.</summary>
    public int Awake { get; set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether agents may keep this computer from being turned off.</summary>
    public bool MayHoldShutdown => (AwakeMode)Awake != AwakeMode.Never;

    /// <summary>Gets or sets a value indicating whether masters may install and update agents here.</summary>
    public bool AllowsInstalls { get; set => Set(ref field, value); }

    /// <summary>Gets or sets whether masters may update this computer. The number is the place of the choice in the list.</summary>
    public int Updates { get; set => Set(ref field, value); }

    /// <summary>Gets or sets a value indicating whether only the private network may connect.</summary>
    public bool IsPrivate { get; set => Set(ref field, value); }

    /// <summary>Gets or sets how long a node may be unreachable, in seconds.</summary>
    public decimal? Unreachable { get; set => Set(ref field, value); }

    /// <summary>Gets or sets how long a node may report nothing, in seconds.</summary>
    public decimal? Silent { get; set => Set(ref field, value); }

    /// <summary>Gets or sets how long a node may keep work waiting, in seconds.</summary>
    public decimal? Queued { get; set => Set(ref field, value); }

    /// <summary>Gets or sets after how many seconds the next orchestrator takes over.</summary>
    public decimal? Takeover { get; set => Set(ref field, value); }

    /// <summary>Gets what happened when the settings were saved.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Reads the settings.</summary>
    internal void Load()
    {
        var settings = store.LoadSettings();
        Name = settings.Name;
        Folder = settings.DefaultFolder;
        IsShared = settings.IsShared;
        Port = settings.Port;
        ShowLimits(settings.Limits);
        Awake = (int)settings.Awake;
        AllowsInstalls = settings.AllowsInstalls;
        Updates = (int)settings.Updates;
        IsPrivate = settings.IsPrivate;
        Unreachable = settings.Orchestrator.UnreachableSeconds;
        Silent = settings.Orchestrator.SilentSeconds;
        Queued = settings.Orchestrator.QueuedSeconds;
        Takeover = settings.Orchestrator.TakeoverSeconds;
        Message = string.Empty;
    }

    /// <summary>Reads the limits again, because they can also be changed in the list of computers.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void LoadLimits() => ShowLimits(store.LoadSettings().Limits);

    /// <summary>Saves the settings. The node reads them within a second.</summary>
    internal void Save()
    {
        if (string.IsNullOrWhiteSpace(Name) || !Directory.Exists(Folder))
        {
            Message = string.IsNullOrWhiteSpace(Name) ? "This computer needs a name." : $"The folder {Folder} does not exist.";
            return;
        }

        var old = store.LoadSettings();
        var settings = old with
        {
            Name = Name.Trim(),
            DefaultFolder = Path.GetFullPath(Folder),
            Address = ChooseAddress(old),
            Port = (int)(Port ?? old.Port),
            IsPrivate = IsPrivate,
            Awake = (AwakeMode)Awake,
            AllowsInstalls = AllowsInstalls,
            Updates = (UpdateChoice)Updates,
            Limits = ReadLimits(old.Limits),
            Orchestrator = ReadPatience(old.Orchestrator),
        };
        store.SaveSettings(settings);
        var needsRestart = (old.Name, old.Port) != (settings.Name, settings.Port);
        Message = needsRestart ? "Saved. The name and the port change when AgentGrid or its service starts again." : "Saved.";
        onSaved();
    }

    /// <summary>Shows the limits.</summary>
    /// <param name="limits">The limits.</param>
    private void ShowLimits(NodeLimits limits)
    {
        MaxAgents = limits.MaxAgents;
        MaxProcessor = limits.MaxCpuPercent;
        ReserveMemory = limits.ReserveMemoryMegabytes;
        AgentMemory = limits.AgentMemoryMegabytes;
        MaxPermission = limits.MaxPermission;
    }

    /// <summary>Reads the limits. An empty box keeps its old value.</summary>
    /// <param name="old">The old limits.</param>
    /// <returns>The limits.</returns>
    private NodeLimits ReadLimits(NodeLimits old) => old with
    {
        MaxAgents = (int)(MaxAgents ?? old.MaxAgents),
        MaxCpuPercent = (int)(MaxProcessor ?? old.MaxCpuPercent),
        ReserveMemoryMegabytes = (int)(ReserveMemory ?? old.ReserveMemoryMegabytes),
        AgentMemoryMegabytes = (int)(AgentMemory ?? old.AgentMemoryMegabytes),
        MaxPermission = MaxPermission,
    };

    /// <summary>Reads how patient an orchestrator is. An empty box keeps its old time.</summary>
    /// <param name="old">The old times.</param>
    /// <returns>The times.</returns>
    private OrchestratorOptions ReadPatience(OrchestratorOptions old) => old with
    {
        UnreachableSeconds = (int)(Unreachable ?? old.UnreachableSeconds),
        SilentSeconds = (int)(Silent ?? old.SilentSeconds),
        QueuedSeconds = (int)(Queued ?? old.QueuedSeconds),
        TakeoverSeconds = (int)(Takeover ?? old.TakeoverSeconds),
    };

    /// <summary>Chooses the address to listen on. An address that already fits the choice stays, because the owner may have entered it.</summary>
    /// <param name="old">The settings so far.</param>
    /// <returns>The address.</returns>
    private string ChooseAddress(NodeSettings old)
    {
        if (old.IsShared == IsShared)
        {
            return old.Address;
        }

        return IsShared ? NodeSettings.AnyAddress : NodeSettings.LoopbackAddress;
    }
}
