// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.App.ViewModels;

/// <summary>Leads through the steps that connect two computers, also when they are in different places.</summary>
/// <param name="tailnet">The private network.</param>
/// <param name="folder">The folder of this computer's node, or an empty string when it has none.</param>
/// <param name="onSaved">Called when the settings of this computer have changed.</param>
internal sealed class ConnectViewModel(ITailnet tailnet, string folder, Action onSaved) : ViewModel
{
    /// <summary>The number of steps with the private network.</summary>
    private const int LongWay = 4;

    /// <summary>The state before the first look.</summary>
    private static readonly TailnetStatus Unknown = new(TailnetState.Stopped, string.Empty, string.Empty, default);

    /// <summary>Stops waiting for the network.</summary>
    private Action _stop = static () => { };

    /// <summary>What is known about the private network.</summary>
    private TailnetStatus _status = Unknown;

    /// <summary>Gets a value indicating whether this computer has a node that can work for others.</summary>
    public bool HasNode => folder.Length > 0;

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

    /// <summary>Gets a value indicating whether the code of this computer is shown.</summary>
    public bool IsHelperCode => Step == ConnectStep.Code && IsHelper;

    /// <summary>Gets a value indicating whether there is a step before this one.</summary>
    public bool HasBack => Step != ConnectStep.Role;

    /// <summary>Gets a value indicating whether there is a step after this one.</summary>
    public bool HasNext => Step != ConnectStep.Code;

    /// <summary>Gets a value indicating whether this step is done.</summary>
    public bool CanGoOn => IsReady && (Step != ConnectStep.Tailscale || _status.State == TailnetState.Connected);

    /// <summary>Gets a value indicating whether nothing is being installed or awaited.</summary>
    public bool IsReady
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanGoOn));
            }
        }
    } = true;

    /// <summary>Gets a value indicating whether Tailscale can be installed with one click.</summary>
    public bool CanInstall => _status.State == TailnetState.Missing && tailnet.CanInstall;

    /// <summary>Gets a value indicating whether the sign-in can start with one click.</summary>
    public bool CanSignIn => _status.State == TailnetState.Disconnected && tailnet.CanConnect;

    /// <summary>Gets a value indicating whether a person has to do this step without AgentGrid.</summary>
    public bool HasHelp => Help.Length > 0;

    /// <summary>Gets what a person has to do without AgentGrid.</summary>
    public string Help => _status.State switch
    {
        TailnetState.Missing when !tailnet.CanInstall && OperatingSystem.IsLinux() => "Run agentgrid-node network in a terminal. It installs Tailscale and asks for your password.",
        TailnetState.Missing when !tailnet.CanInstall => $"Install Tailscale from {Tailscale.Page}, open it and sign in.",
        TailnetState.Disconnected when !tailnet.CanConnect => "Run sudo tailscale up in a terminal and open the link it shows.",
        _ => string.Empty,
    };

    /// <summary>Gets what is going on.</summary>
    public string Message
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Gets the page to sign in on, once Tailscale has named it.</summary>
    public Uri? Link
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(HasLink));
            }
        }
    }

    /// <summary>Gets a value indicating whether there is a page to sign in on.</summary>
    public bool HasLink => Link is not null;

    /// <summary>Gets the code that lets a master use this computer.</summary>
    public string Code
    {
        get;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Shows the first step.</summary>
    internal void Open()
    {
        (Step, Code, Message, IsOpen) = (ConnectStep.Role, string.Empty, string.Empty, true);
        SetStatus(Unknown);
    }

    /// <summary>Hides the steps.</summary>
    internal void Close()
    {
        _stop();
        IsOpen = false;
    }

    /// <summary>Goes to the step before.</summary>
    internal void Back()
    {
        _stop();
        Step = Step == ConnectStep.Code && !IsAnywhere ? ConnectStep.Network : Step - 1;
    }

    /// <summary>Goes to the next step.</summary>
    /// <returns>A task that ends when the step is ready.</returns>
    internal async Task NextAsync()
    {
        Step = Step == ConnectStep.Network && !IsAnywhere ? ConnectStep.Code : Step + 1;
        if (IsTailscale)
        {
            await CheckAsync();
        }

        if (IsHelperCode)
        {
            Share();
        }
    }

    /// <summary>Looks how far the private network is.</summary>
    /// <returns>A task that ends when that is known.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CheckAsync() => RunAsync("Looking for Tailscale…", static (_, _) => Task.CompletedTask);

    /// <summary>Installs Tailscale.</summary>
    /// <returns>A task that ends with the installer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InstallAsync() => RunAsync("Installing Tailscale. Windows asks for your permission…", (_, cancellationToken) => tailnet.InstallAsync(cancellationToken));

    /// <summary>Connects this computer.</summary>
    /// <returns>A task that ends when the user has signed in.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SignInAsync() => RunAsync("Waiting for your sign-in…", (links, cancellationToken) => tailnet.ConnectAsync(links.Report, cancellationToken));

    /// <summary>Does one part of the setup and looks how far it is then.</summary>
    /// <param name="message">What is going on.</param>
    /// <param name="work">The part.</param>
    /// <returns>A task that ends with it.</returns>
    private async Task RunAsync(string message, Func<IProgress<Uri>, CancellationToken, Task> work)
    {
        using var stop = new CancellationTokenSource();
        _stop = stop.Cancel;
        (IsReady, Message) = (false, message);
        try
        {
            // The address can arrive after the sign-in, when nobody needs it any more.
            await work(new Progress<Uri>(link => Link = IsReady ? null : link), stop.Token);
            SetStatus(await tailnet.ReadAsync(stop.Token));
            Message = _status.Describe();
        }
        catch (OperationCanceledException)
        {
            Message = string.Empty;
        }
        catch (IOException exception)
        {
            Message = exception.Message;
        }
        finally
        {
            _stop = static () => { };
            (Link, IsReady) = (null, true);
        }
    }

    /// <summary>Lets the other computer connect to this one.</summary>
    private void Share()
    {
        var store = new NodeStore(folder);
        var settings = store.LoadSettings();
        var address = settings.Address == NodeSettings.LoopbackAddress ? NodeSettings.AnyAddress : settings.Address;
        store.SaveSettings(settings with { Address = address, IsPrivate = IsAnywhere });
        Code = NodeHost.CreateTicket(folder, IsAnywhere ? _status.Address : string.Empty).ToString();
        onSaved();
    }

    /// <summary>Keeps what is known about the private network.</summary>
    /// <param name="status">The state.</param>
    private void SetStatus(TailnetStatus status)
    {
        _status = status;
        Raise(nameof(CanInstall));
        Raise(nameof(CanSignIn));
        Raise(nameof(Help));
        Raise(nameof(HasHelp));
        Raise(nameof(CanGoOn));
    }

    /// <summary>Reports everything that depends on the step.</summary>
    private void RaiseStep()
    {
        Raise(nameof(Title));
        Raise(nameof(IsRole));
        Raise(nameof(IsNetwork));
        Raise(nameof(IsTailscale));
        Raise(nameof(IsMasterCode));
        Raise(nameof(IsHelperCode));
        Raise(nameof(HasBack));
        Raise(nameof(HasNext));
        Raise(nameof(CanGoOn));
    }
}
