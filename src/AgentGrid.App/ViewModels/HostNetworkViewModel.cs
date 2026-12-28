// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows how this computer reaches another one, and changes that: to Tailscale, to another address or back.</summary>
internal sealed class HostNetworkViewModel : ViewModel
{
    /// <summary>The end of every name in the network of Tailscale.</summary>
    private const string PrivateName = ".ts.net";

    /// <summary>How long the other computer may take to answer at a new address.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    /// <summary>The other computer's network.</summary>
    private readonly RemoteTailnet _remote;

    /// <summary>Gets what is remembered of the other computer.</summary>
    private readonly Func<SavedHost> _getSaved;

    /// <summary>Remembers the address to use first, or an empty string for the one that worked last.</summary>
    private readonly Action<string> _prefer;

    /// <summary>Persists the selected relay port for this pairing only.</summary>
    private readonly Action<int> _setRelay;

    /// <summary>Initializes a new instance of the <see cref="HostNetworkViewModel"/> class.</summary>
    /// <param name="link">The connection.</param>
    /// <param name="own">The private network of this computer.</param>
    /// <param name="getSaved">Gets what is remembered of the other computer.</param>
    /// <param name="prefer">Remembers the address to use first and connects again.</param>
    /// <param name="setRelay">Persists the optional relay.</param>
    public HostNetworkViewModel(NodeLink link, ITailnet own, Func<SavedHost> getSaved, Action<string> prefer, Action<int> setRelay)
    {
        _setRelay = setRelay;
        RelayPort = getSaved().RelayPort;
        (_getSaved, _prefer, _remote) = (getSaved, prefer, new(link));
        Here = new(own, TailnetViewModel.ThisComputer, OperatingSystem.IsLinux);
        There = new(_remote, getSaved().Name, () => link.Platform.StartsWith("linux", StringComparison.Ordinal));
        Here.PropertyChanged += (_, _) => Raise(nameof(CanSwitch));
        There.PropertyChanged += (_, _) => Raise(nameof(CanSwitch));
    }

    /// <summary>Gets Tailscale on this computer.</summary>
    public TailnetViewModel Here { get; }

    /// <summary>Gets Tailscale on the other computer.</summary>
    public TailnetViewModel There { get; }

    /// <summary>Gets or sets the proposed local end of the relay.</summary>
    public int RelayPort { get; set; }

    /// <summary>Gets a value indicating whether this pairing permits alternate routes.</summary>
    public bool AllowsRelay => _getSaved().RemoteProfile == Guid.Empty;

    /// <summary>Gets the registration identifier shown to the node owner.</summary>
    public string DeviceId => Core.Security.Secrets.DeviceId(Core.Security.Secrets.Hash(_getSaved().Token));

    /// <summary>Gets how the computers are connected now.</summary>
    public string Route { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets a value indicating whether the other computer can be asked.</summary>
    public bool IsOnline
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanSwitch));
            }
        }
    }

    /// <summary>Gets a value indicating whether the choices are shown.</summary>
    public bool IsOpen { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether no change is going on.</summary>
    public bool IsReady
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanSwitch));
            }
        }
    } = true;

    /// <summary>Gets a value indicating whether the switch can start.</summary>
    public bool CanSwitch => IsReady && IsOnline && Here.IsReady && There.IsReady;

    /// <summary>Gets a value indicating whether an address was chosen that is used first.</summary>
    public bool IsFixed => _getSaved().Preferred.Length > 0;

    /// <summary>Gets or sets an address that the user enters.</summary>
    public string Address { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets what happened.</summary>
    public string Message { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Checks whether an address belongs to Tailscale.</summary>
    /// <param name="address">The address or name.</param>
    /// <returns>Whether it does.</returns>
    internal static bool IsPrivate(string address) =>
        address.EndsWith(PrivateName, StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(address, out var number) && !IPAddress.IsLoopback(number) && HostAddresses.IsPrivate(number));

    /// <summary>Shows how the computers are connected.</summary>
    /// <param name="address">The address in use.</param>
    /// <param name="isOnline">Whether they are connected.</param>
    /// <param name="relayed">Whether direct routes failed and a relay is in use.</param>
    internal void Show(string address, bool isOnline, bool relayed = false)
    {
        IsOnline = isOnline;
        if (isOnline && relayed)
        {
            Route = $"Connected through relay · 127.0.0.1:{_getSaved().RelayPort} · Pinned TLS";
            return;
        }

        var way = IsPrivate(address) ? "over Tailscale" : "over the local network";
        Route = isOnline ? $"Connected {way}, {address}" : "Not connected now.";
    }

    /// <summary>Applies a fallback without changing the trusted node identity.</summary>
    internal void ApplyRelay()
    {
        if (!AllowsRelay || RelayPort is < 0 or > IPEndPoint.MaxPort)
        {
            Message = "Choose a local port between 1 and 65535, or zero to disable the relay.";
            return;
        }

        _setRelay(RelayPort);
        Message = RelayPort == 0 ? "Relay disabled. Trying direct addresses." : "Relay saved. Trying direct addresses first.";
    }

    /// <summary>Shows or hides the choices.</summary>
    /// <returns>A task that ends when it is known how far both computers are.</returns>
    internal async Task ToggleAsync()
    {
        IsOpen = !IsOpen;
        Message = string.Empty;
        if (!IsOpen)
        {
            Here.Reset();
            There.Reset();
            return;
        }

        await Task.WhenAll(Here.CheckAsync(), IsOnline ? There.CheckAsync() : Task.CompletedTask);
    }

    /// <summary>Sets up what is missing on both computers and uses Tailscale from now on, wherever they are.</summary>
    /// <returns>A task that ends when that works, or when a person has to do something.</returns>
    internal async Task SwitchAsync()
    {
        if (!CanSwitch)
        {
            return;
        }

        // One after the other, because the browser remembers the account of the first sign-in for the second.
        var name = _getSaved().Name;
        (IsReady, Message) = (false, $"Setting up Tailscale here and on {name}…");
        try
        {
            await (Here.IsConnected ? Task.CompletedTask : Here.SetUpAsync());
            await (Here.IsConnected && !There.IsConnected ? There.SetUpAsync() : Task.CompletedTask);
        }
        finally
        {
            IsReady = true;
        }

        if (!Here.IsConnected || !There.IsConnected)
        {
            Message = $"{(Here.IsConnected ? name : "This computer")} is not connected to Tailscale yet. See what it needs above, then try again.";
            return;
        }

        var (here, there) = (FindNetwork(Here.Status.Name), FindNetwork(There.Status.Name));
        var hint = here == there
            ? $"Check that {name} accepts other computers and that its firewall lets AgentGrid in."
            : $"This computer is in the network {here}, but {name} is in {there}. Sign in with the same account on both.";
        hint = _remote.IsOpen ? hint : $"AgentGrid on {name} only listens on one address. Run agentgrid-node listen 0.0.0.0 there.";
        await UseAsync(There.Status.Address, hint);
    }

    /// <summary>Uses the address that the user has entered.</summary>
    /// <returns>A task that ends when that works, or not.</returns>
    internal async Task UseAddressAsync()
    {
        if (IsReady && Address.Trim() is { Length: > 0 } address)
        {
            await UseAsync(address, string.Empty);
        }
    }

    /// <summary>Uses the address that worked last again, whichever it is.</summary>
    internal void Release()
    {
        _prefer(string.Empty);
        Raise(nameof(IsFixed));
        Message = "AgentGrid uses the local network when both computers are in it, and otherwise what works.";
    }

    /// <summary>Finds the network in the full name of a computer.</summary>
    /// <param name="name">The name.</param>
    /// <returns>Everything after the first dot.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string FindNetwork(string name) => name[(name.IndexOf('.') + 1)..];

    /// <summary>Uses an address when the other computer answers there with its own certificate.</summary>
    /// <param name="address">The address.</param>
    /// <param name="hint">What to look at when it does not.</param>
    /// <returns>A task that ends when that is known.</returns>
    private async Task UseAsync(string address, string hint)
    {
        (IsReady, Message) = (false, $"Trying {address}…");
        try
        {
            using var deadline = new CancellationTokenSource(Patience);
            await using var channel = await HostFinder.FindAsync(_getSaved().ToEndpoint() with { Hosts = [address] }, deadline.Token);
            _prefer(address);
            Raise(nameof(IsFixed));
            Address = string.Empty;
            Message = IsPrivate(address)
                ? $"AgentGrid uses Tailscale for {_getSaved().Name} from now on, also when you are somewhere else."
                : $"AgentGrid uses {address} first from now on.";
        }
        catch (OperationCanceledException)
        {
            Message = $"{address} did not answer in time. {hint}".TrimEnd();
        }
        catch (IOException exception)
        {
            Message = $"{exception.Message} {hint}".TrimEnd();
        }
        finally
        {
            IsReady = true;
        }
    }
}
