// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Network;

namespace AgentGrid.App.ViewModels;

/// <summary>Installs Tailscale on a computer and signs it in.</summary>
/// <param name="tailnet">The private network of the computer.</param>
/// <param name="computer">What the computer is called in a sentence.</param>
/// <param name="isLinux">Finds out whether the computer runs Linux.</param>
internal sealed class TailnetViewModel(ITailnet tailnet, string computer, Func<bool> isLinux) : ViewModel
{
    /// <summary>What this computer is called in a sentence.</summary>
    internal const string ThisComputer = "this computer";

    /// <summary>How often to look whether the service runs after the installation.</summary>
    private const int StartAttempts = 5;

    /// <summary>The time between two looks.</summary>
    private static readonly TimeSpan StartTime = TimeSpan.FromSeconds(2);

    /// <summary>The state before the first look.</summary>
    private static readonly TailnetStatus Unknown = new(TailnetState.Stopped, string.Empty, string.Empty, default);

    /// <summary>Stops waiting for the network.</summary>
    private Action _stop = static () => { };

    /// <summary>Gets what is known about the network.</summary>
    public TailnetStatus Status { get; private set; } = Unknown;

    /// <summary>Gets a value indicating whether the computer is in the network.</summary>
    public bool IsConnected => IsReady && Status.State == TailnetState.Connected;

    /// <summary>Gets a value indicating whether nothing is being installed or awaited.</summary>
    public bool IsReady
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(IsConnected));
            }
        }
    } = true;

    /// <summary>Gets a value indicating whether AgentGrid can do the next step.</summary>
    public bool CanSetUp => CanInstall || CanSignIn;

    /// <summary>Gets a value indicating whether Tailscale can be installed with one click.</summary>
    public bool CanInstall => Status.State == TailnetState.Missing && tailnet.CanInstall;

    /// <summary>Gets a value indicating whether the sign-in can start with one click.</summary>
    public bool CanSignIn => Status.State == TailnetState.Disconnected && tailnet.CanConnect;

    /// <summary>Gets a value indicating whether a person has to do this step without AgentGrid.</summary>
    public bool HasHelp => Help.Length > 0;

    /// <summary>Gets what a person has to do without AgentGrid.</summary>
    public string Help => Status.State switch
    {
        TailnetState.Missing when !tailnet.CanInstall && isLinux() => $"Run agentgrid-node network in a terminal on {computer}. It installs Tailscale and asks for your password.",
        TailnetState.Missing when !tailnet.CanInstall => $"On {computer}, install Tailscale from {Tailscale.Page}, open it and sign in.",
        TailnetState.Disconnected when !tailnet.CanConnect => $"Run sudo tailscale up in a terminal on {computer} and open the link it shows.",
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

    /// <summary>Forgets what was known.</summary>
    internal void Reset()
    {
        Stop();
        Message = string.Empty;
        SetStatus(Unknown);
    }

    /// <summary>Stops waiting.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Stop() => _stop();

    /// <summary>Looks how far the network is.</summary>
    /// <returns>A task that ends when that is known.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CheckAsync() => RunAsync("Looking for Tailscale…", static (_, _) => Task.CompletedTask);

    /// <summary>Does everything that is missing: installs Tailscale, waits until it runs and connects the computer.</summary>
    /// <returns>A task that ends when the computer is connected, or when a person has to do something.</returns>
    internal async Task SetUpAsync()
    {
        await CheckAsync();
        if (CanInstall)
        {
            await InstallAsync();
        }

        // The service needs a moment after the installation.
        for (var attempt = 0; attempt < StartAttempts && Status.State == TailnetState.Stopped; attempt++)
        {
            await Task.Delay(StartTime);
            await CheckAsync();
        }

        if (CanSignIn)
        {
            await SignInAsync();
        }
    }

    /// <summary>Installs Tailscale.</summary>
    /// <returns>A task that ends with the installer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InstallAsync() => RunAsync(
        computer == ThisComputer ? "Installing Tailscale. Windows asks for your permission…" : $"Installing Tailscale on {computer}. Its screen may ask for permission…",
        (_, cancellationToken) => tailnet.InstallAsync(cancellationToken));

    /// <summary>Connects the computer.</summary>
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
            Message = Status.Describe(computer);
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

    /// <summary>Keeps what is known about the network.</summary>
    /// <param name="status">The state.</param>
    private void SetStatus(TailnetStatus status)
    {
        Status = status;
        Raise(nameof(CanInstall));
        Raise(nameof(CanSignIn));
        Raise(nameof(CanSetUp));
        Raise(nameof(Help));
        Raise(nameof(HasHelp));
        Raise(nameof(IsConnected));
    }
}
