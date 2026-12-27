// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Leads through the steps that connect two computers, also when they are in different places.</summary>
internal sealed class ConnectViewModel : ViewModel
{
    /// <summary>The number of steps with the private network.</summary>
    private const int LongWay = 4;

    /// <summary>The folder of this computer's node, or an empty string when it has none.</summary>
    private readonly string _folder;

    /// <summary>Called when the settings of this computer have changed.</summary>
    private readonly Action _onSaved;

    /// <summary>Initializes a new instance of the <see cref="ConnectViewModel"/> class.</summary>
    /// <param name="tailnet">The private network.</param>
    /// <param name="folder">The folder of this computer's node, or an empty string when it has none.</param>
    /// <param name="onSaved">Called when the settings of this computer have changed.</param>
    public ConnectViewModel(ITailnet tailnet, string folder, Action onSaved)
    {
        (_folder, _onSaved) = (folder, onSaved);
        Network = new(tailnet, TailnetViewModel.ThisComputer, OperatingSystem.IsLinux);
        Network.PropertyChanged += (_, _) => Raise(nameof(CanGoOn));
    }

    /// <summary>Gets the private network of this computer.</summary>
    public TailnetViewModel Network { get; }

    /// <summary>Gets a value indicating whether this computer has a node that can work for others.</summary>
    public bool HasNode => _folder.Length > 0;

    /// <summary>Gets a value indicating whether the steps are shown.</summary>
    public bool IsOpen
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    }

    /// <summary>Gets the step that is shown.</summary>
    public ConnectStep Step
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                RaiseStep();
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether this computer works for a master on another one.</summary>
    public bool IsHelper { get; set => Set(ref field, value); }

    /// <summary>Gets or sets a value indicating whether the computers can be in different places.</summary>
    public bool IsAnywhere
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Title));
            }
        }
    } = true;

    /// <summary>Gets the step and its name.</summary>
    public string Title
    {
        get
        {
            var number = (int)Step + (Step == ConnectStep.Code && !IsAnywhere ? 0 : 1);
            var name = Step switch
            {
                ConnectStep.Role => "What is this computer for?",
                ConnectStep.Network => "Where are the two computers?",
                ConnectStep.Tailscale => "Set up Tailscale on this computer",
                _ => "Exchange the pairing code",
            };
            return $"{number} of {(IsAnywhere ? LongWay : LongWay - 1)}: {name}";
        }
    }

    /// <summary>Gets a value indicating whether the first step is shown.</summary>
    public bool IsRole => Step == ConnectStep.Role;

    /// <summary>Gets a value indicating whether the choice of the network is shown.</summary>
    public bool IsNetwork => Step == ConnectStep.Network;

    /// <summary>Gets a value indicating whether the private network is being set up.</summary>
    public bool IsTailscale => Step == ConnectStep.Tailscale;

    /// <summary>Gets a value indicating whether a master enters the code of the other computer.</summary>
    public bool IsMasterCode => Step == ConnectStep.Code && !IsHelper;

    /// <summary>Gets a value indicating whether a master looks for the other computer in the local network.</summary>
    public bool IsNearby => IsMasterCode && !IsAnywhere;

    /// <summary>Gets a value indicating whether the code of this computer is shown.</summary>
    public bool IsHelperCode => Step == ConnectStep.Code && IsHelper;

    /// <summary>Gets a value indicating whether there is a step before this one.</summary>
    public bool HasBack => Step != ConnectStep.Role;

    /// <summary>Gets a value indicating whether there is a step after this one.</summary>
    public bool HasNext => Step != ConnectStep.Code;

    /// <summary>Gets a value indicating whether this step is done.</summary>
    public bool CanGoOn => Network.IsReady && (Step != ConnectStep.Tailscale || Network.IsConnected);

    /// <summary>Gets the code that lets a master use this computer.</summary>
    public string Code
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets the short form of the code, for a master in the same network.</summary>
    public string ShortCode
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets or sets what looks for the other computer in the local network.</summary>
    internal Action OnNearby { get; set; } = static () => { };

    /// <summary>Shows the first step.</summary>
    internal void Open()
    {
        (Step, Code, ShortCode, IsOpen) = (ConnectStep.Role, string.Empty, string.Empty, true);
        Network.Reset();
    }

    /// <summary>Hides the steps.</summary>
    internal void Close()
    {
        Network.Stop();
        IsOpen = false;
    }

    /// <summary>Goes to the step before.</summary>
    internal void Back()
    {
        Network.Stop();
        Step = Step == ConnectStep.Code && !IsAnywhere ? ConnectStep.Network : Step - 1;
    }

    /// <summary>Goes to the next step.</summary>
    /// <returns>A task that ends when the step is ready.</returns>
    internal async Task NextAsync()
    {
        Step = Step == ConnectStep.Network && !IsAnywhere ? ConnectStep.Code : Step + 1;
        if (IsTailscale)
        {
            await Network.CheckAsync();
        }

        if (IsNearby)
        {
            OnNearby();
        }

        if (IsHelperCode)
        {
            Share();
        }
    }

    /// <summary>Lets the other computer connect to this one.</summary>
    private void Share()
    {
        var store = new NodeStore(_folder);
        var settings = store.LoadSettings();
        var address = settings.Address == NodeSettings.LoopbackAddress ? NodeSettings.AnyAddress : settings.Address;
        store.SaveSettings(settings with { Address = address, IsPrivate = IsAnywhere });
        var ticket = NodeHost.CreateTicket(_folder, IsAnywhere ? Network.Status.Address : string.Empty);
        (Code, ShortCode) = (ticket.ToString(), IsAnywhere ? string.Empty : ticket.ShortCode);
        _onSaved();
    }

    /// <summary>Reports everything that depends on the step.</summary>
    private void RaiseStep()
    {
        Raise(nameof(Title));
        Raise(nameof(IsRole));
        Raise(nameof(IsNetwork));
        Raise(nameof(IsTailscale));
        Raise(nameof(IsMasterCode));
        Raise(nameof(IsNearby));
        Raise(nameof(IsHelperCode));
        Raise(nameof(HasBack));
        Raise(nameof(HasNext));
        Raise(nameof(CanGoOn));
    }
}
