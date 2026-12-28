// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Remote;

namespace AgentGrid.App.ViewModels;

/// <summary>Reviews and connects persistent remote node profiles.</summary>
internal sealed class RemoteViewModel : ViewModel, IDisposable
{
    /// <summary>Creates an approved remote profile.</summary>
    private readonly Func<bool, string, string, CancellationToken, Task> _connect;

    /// <summary>Reconnects an existing profile.</summary>
    private readonly Func<Guid, CancellationToken, Task> _reconnect;

    /// <summary>Reads the managed hosts.</summary>
    private readonly Func<HostViewModel[]> _hosts;

    /// <summary>Discovers available distributions.</summary>
    private readonly Func<CancellationToken, Task<string[]>> _distributions;

    /// <summary>Reads existing SSH aliases.</summary>
    private readonly Func<string[]> _profiles;

    /// <summary>The current cancellable action.</summary>
    private CancellationTokenSource? _operation;

    /// <summary>Initializes a new instance of the <see cref="RemoteViewModel"/> class.</summary>
    /// <param name="main">The Master owning profiles and connections.</param>
    internal RemoteViewModel(MainViewModel main)
        : this(
            main.Remotes.ConnectAsync,
            main.Remotes.ReconnectAsync,
            () => ManagedHosts(main),
            RemoteDiscovery.DistributionsAsync,
            static () => RemoteDiscovery.Profiles(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config")))
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RemoteViewModel"/> class with replaceable host operations.</summary>
    /// <param name="connect">Creates a reviewed profile.</param>
    /// <param name="reconnect">Reconnects a known profile.</param>
    /// <param name="hosts">Reads paired hosts.</param>
    /// <param name="distributions">Discovers WSL.</param>
    /// <param name="profiles">Reads SSH aliases.</param>
    internal RemoteViewModel(
        Func<bool, string, string, CancellationToken, Task> connect,
        Func<Guid, CancellationToken, Task> reconnect,
        Func<HostViewModel[]> hosts,
        Func<CancellationToken, Task<string[]>> distributions,
        Func<string[]> profiles) =>
        (_connect, _reconnect, _hosts, _distributions, _profiles) = (connect, reconnect, hosts, distributions, profiles);

    /// <summary>Gets whether this platform can run WSL.</summary>
    public bool SupportsWsl { get; } = OperatingSystem.IsWindows();

    /// <summary>Gets or sets the connection kind, WSL followed by SSH.</summary>
    public int Kind
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Name = string.Empty;
            Consent = false;
            Raise(nameof(IsWsl));
            Raise(nameof(Choices));
            Raise(nameof(HasChoices));
            Raise(nameof(TargetLabel));
            Raise(nameof(TargetHint));
            Raise(nameof(ConnectionHint));
            Raise(nameof(CanApprove));
            Raise(nameof(CanConnect));
        }
    } = OperatingSystem.IsWindows() ? 0 : 1;

    /// <summary>Gets whether the target is a WSL distribution.</summary>
    public bool IsWsl => Kind == 0;

    /// <summary>Gets the target field label.</summary>
    public string TargetLabel => IsWsl ? "Distribution name" : "SSH profile";

    /// <summary>Gets an example target.</summary>
    public string TargetHint => IsWsl ? "Ubuntu" : "build-server";

    /// <summary>Gets the authentication guidance for the selected route.</summary>
    public string ConnectionHint => IsWsl
        ? "Uses your default Linux user in the selected distribution. Project paths and terminals remain native to Linux."
        : "Verify the host key in OpenSSH first. AgentGrid prompts for a password or key passphrase when needed.";

    /// <summary>Gets or sets the reviewed profile or distribution name.</summary>
    public string Name
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Consent = false;
            Raise(nameof(CanApprove));
            Raise(nameof(CanConnect));
        }
    } = string.Empty;

    /// <summary>Gets or sets an optional trusted native executable to stage.</summary>
    public string Binary
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Consent = false;
            Raise(nameof(CanApprove));
            Raise(nameof(CanConnect));
        }
    } = string.Empty;

    /// <summary>Gets or sets explicit permission to create and start the profile.</summary>
    public bool Consent
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(CanConnect));
            Status = CanConnect ? $"Ready to create a profile on {Name}." : "Review the target and approve the connection.";
        }
    }

    /// <summary>Gets whether an operation is running.</summary>
    public bool Busy { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); }

    /// <summary>Gets whether the form can be changed.</summary>
    public bool CanEdit => !Busy;

    /// <summary>Gets whether the selected target and executable can be submitted.</summary>
    public bool CanConnect => CanApprove && Consent && !Busy;

    /// <summary>Gets whether the entered target and executable can be reviewed.</summary>
    public bool CanApprove => ValidName && (Binary.Length == 0 || Path.IsPathFullyQualified(Binary));

    /// <summary>Gets discovered WSL distributions.</summary>
    public string[] Distributions { get; private set; } = [];

    /// <summary>Gets imported OpenSSH aliases.</summary>
    public string[] Profiles { get; private set; } = [];

    /// <summary>Gets the options for the selected route.</summary>
    public string[] Choices => IsWsl ? Distributions : Profiles;

    /// <summary>Gets whether discovery found selectable names.</summary>
    public bool HasChoices => Choices.Length > 0;

    /// <summary>Gets saved remote nodes.</summary>
    public HostViewModel[] Hosts { get; private set; } = [];

    /// <summary>Gets whether a remote node has been paired.</summary>
    public bool HasHosts => Hosts.Length > 0;

    /// <summary>Gets or sets the node to reconnect.</summary>
    public HostViewModel? Selected
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanReconnect));
            }
        }
    }

    /// <summary>Gets whether the selected node can reconnect.</summary>
    public bool CanReconnect => !Busy && Selected is not null;

    /// <summary>Gets the most recent operation feedback.</summary>
    public string Status { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = "Choose WSL or an SSH profile to add a node.";

    /// <summary>Gets whether the selected route and name are valid.</summary>
    private bool ValidName => IsWsl ? SupportsWsl && RemoteDiscovery.IsDistribution(Name) : RemoteDiscovery.IsSafeName(Name);

    /// <inheritdoc/>
    public void Dispose()
    {
        _operation?.Cancel();
        _operation?.Dispose();
    }

    /// <summary>Refreshes the live paired host list.</summary>
    internal void Refresh()
    {
        var selected = Selected?.Saved.Id;
        Hosts = _hosts();
        Selected = Array.Find(Hosts, host => host.Saved.Id == selected);
        Raise(nameof(Hosts));
        Raise(nameof(HasHosts));
    }

    /// <summary>Reads available names without starting a remote process.</summary>
    /// <returns>The discovery operation.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DiscoverAsync() => RunAsync(
    async token =>
    {
        Profiles = _profiles();
        Distributions = await _distributions(token);
        Raise(nameof(Profiles));
        Raise(nameof(Distributions));
        Raise(nameof(Choices));
        Raise(nameof(HasChoices));
        Status = Choices.Length == 0 ? "No saved names found. Enter a distribution name or SSH profile to continue." : "Discovery finished. Select a name or enter one below.";
    },
    "Looking for local distributions and SSH profiles…");

    /// <summary>Starts only a target for which the operator has reviewed consent.</summary>
    /// <returns>The connection attempt.</returns>
    internal async Task ConnectAsync()
    {
        if (!CanConnect)
        {
            Status = "Enter a valid target, choose an absolute executable path if needed, and approve creating this profile.";
            return;
        }

        var (wsl, name, binary) = (IsWsl, Name, Binary);
        Consent = false;
        await RunAsync(
        async token =>
        {
            await _connect(wsl, name, binary, token);
            Status = $"{name} is paired. Its agents appear in the Master when ready.";
        },
        wsl ? $"Starting {name}…" : $"Connecting to {name}… Complete any SSH authentication prompt.");
    }

    /// <summary>Restores a previously paired node without recreating its profile.</summary>
    /// <returns>The reconnect attempt.</returns>
    internal async Task ReconnectAsync()
    {
        if (!CanReconnect || Selected is not { } selected)
        {
            return;
        }

        await RunAsync(
        async token =>
        {
            await _reconnect(selected.Saved.Id, token);
            Status = $"Reconnected to {selected.Name}.";
        },
        $"Reconnecting to {selected.Name}…");
    }

    /// <summary>Stops the active discovery or connection attempt.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Cancel() => _operation?.Cancel();

    /// <summary>Reads only hosts created through the managed remote setup.</summary>
    /// <param name="main">The owning Master.</param>
    /// <returns>The managed hosts.</returns>
    private static HostViewModel[] ManagedHosts(MainViewModel main)
    {
        var hosts = new List<HostViewModel>();
        foreach (var host in main.Hosts)
        {
            if (host.Saved.RemoteProfile != Guid.Empty)
            {
                hosts.Add(host);
            }
        }

        return [.. hosts];
    }

    /// <summary>Runs one cancellable action and presents recoverable errors.</summary>
    /// <param name="action">The approved action.</param>
    /// <param name="status">Progress text.</param>
    /// <returns>The completed attempt.</returns>
    private async Task RunAsync(Func<CancellationToken, Task> action, string status)
    {
        if (Busy)
        {
            return;
        }

        using var operation = new CancellationTokenSource();
        _operation = operation;
        Busy = true;
        Status = status;
        RaiseState();
        try
        {
            await action(operation.Token);
        }
        catch (OperationCanceledException)
        {
            Status = "Cancelled. You can retry when ready.";
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Status = $"Could not finish. {exception.Message}";
        }
        finally
        {
            _operation = null;
            Busy = false;
            Refresh();
            RaiseState();
        }
    }

    /// <summary>Refreshes controls affected by an operation.</summary>
    private void RaiseState()
    {
        Raise(nameof(CanEdit));
        Raise(nameof(CanConnect));
        Raise(nameof(CanReconnect));
    }
}
