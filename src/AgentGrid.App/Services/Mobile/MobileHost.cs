// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using AgentGrid.App.Services.Mobile.Push;
using AgentGrid.Core.Mobile;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;

namespace AgentGrid.App.Services.Mobile;

/// <summary>Owns a separate, explicitly enabled private listener for mobile devices.</summary>
internal sealed partial class MobileHost : IAsyncDisposable
{
    /// <summary>Bound on simultaneous TLS sessions.</summary>
    private const int Capacity = 16;

    /// <summary>Invitation clock.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Root for the dedicated certificate and private state.</summary>
    private readonly string _folder;

    /// <summary>Private registration store.</summary>
    private readonly string _path;

    /// <summary>Executes scoped operations on the desktop.</summary>
    private readonly Func<MobileDevice, MobileRequest, CancellationToken, Task<MobileReply>> _handle;

    /// <summary>Reads the inbox for push alerts.</summary>
    private readonly Func<MobileTask[]> _tasks;

    /// <summary>Protects access changes and receipts.</summary>
    private readonly Lock _gate = new();

    /// <summary>The startup provider settings retained when the local Firebase override is cleared.</summary>
    private readonly MobilePushSettings _pushDefaults;

    /// <summary>Protects sender replacement from an in-flight delivery.</summary>
    private readonly SemaphoreSlim _pushGate = new(1, 1);

    /// <summary>Notification provider client.</summary>
    private MobilePushSender _push;

    /// <summary>Current persistent profile.</summary>
    private MobileProfile _profile = new();

    /// <summary>One-use invitation.</summary>
    private MobileRegistration? _offer;

    /// <summary>Active listener lifetime.</summary>
    private CancellationTokenSource? _stop;

    /// <summary>All listener and notification operations.</summary>
    private Task _work = Task.CompletedTask;

    /// <summary>Identity shown to prospective devices.</summary>
    private string _fingerprint = string.Empty;

    /// <summary>Initializes a new instance of the <see cref="MobileHost"/> class.</summary>
    /// <param name="folder">Master storage.</param>
    /// <param name="handle">Desktop callbacks.</param>
    /// <param name="tasks">Current task states.</param>
    /// <param name="clock">Invitation clock.</param>
    /// <param name="sender">Optional provider transport owned and disposed by the host.</param>
    internal MobileHost(
        string folder,
        Func<MobileDevice, MobileRequest, CancellationToken, Task<MobileReply>> handle,
        Func<MobileTask[]> tasks,
        TimeProvider? clock = null,
        MobilePushSender? sender = null)
    {
        _push = sender ?? new();
        _pushDefaults = _push.Settings;
        _clock = clock ?? TimeProvider.System;
        _folder = Path.Combine(folder, "mobile");
        _path = Path.Combine(_folder, "access.json");
        (_handle, _tasks) = (handle, tasks);
        RestoreAccess();
    }

    /// <summary>Occurs when registration or listener status changes.</summary>
    internal event EventHandler? Changed;

    /// <summary>Gets the private IPv4 interfaces on this computer.</summary>
    internal static string[] Addresses => LocalAddresses();

    /// <summary>Gets whether the owner enabled access.</summary>
    internal bool Enabled => _stop is not null;

    /// <summary>Gets the selected interface.</summary>
    internal string Address => _profile.Address;

    /// <summary>Gets the bound port.</summary>
    internal int Port => _profile.Port;

    /// <summary>Gets the registration list without credentials.</summary>
    internal MobileDevice[] Devices => Array.ConvertAll(_profile.Registrations, static entry => entry.Device);

    /// <summary>Gets the Apple settings hint from the active sender.</summary>
    internal string AppleSetup => _push.AppleSetup;

    /// <summary>Gets the Firebase settings hint from the active sender.</summary>
    internal string AndroidSetup => _push.AndroidSetup;

    /// <summary>Gets the current state of notifications.</summary>
    internal string AlertStatus { get; private set; } = "Allow notifications on the phone after pairing.";

    /// <summary>Gets the deadline of the current invitation.</summary>
    internal DateTimeOffset Expires { get; private set; } = DateTimeOffset.MinValue;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await EndAsync().ConfigureAwait(false);
        await _pushGate.WaitAsync().ConfigureAwait(false);
        try
        {
            _push.Dispose();
        }
        finally
        {
            _ = _pushGate.Release();
        }

        _pushGate.Dispose();
    }

    /// <summary>Starts the private listener and saves the exact bound address.</summary>
    /// <param name="address">Local private IP.</param>
    /// <param name="port">Local TCP port.</param>
    /// <exception cref="ArgumentException">No such private address.</exception>
    /// <exception cref="InvalidOperationException">Already running.</exception>
    internal void Start(string address, int port)
    {
        if (Enabled || !_work.IsCompleted)
        {
            throw new InvalidOperationException("Stop the current listener first.");
        }

        if (Array.IndexOf(Addresses, address) < 0)
        {
            throw new ArgumentException("Choose a local private IPv4 address.", nameof(address));
        }

        var (listener, certificate) = Bind(address, port);
        _stop = new();
        _work = Task.WhenAll(ServeAsync(listener, certificate, _stop.Token), MonitorAsync(_stop.Token));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Disables automatic restore and disconnects every session.</summary>
    /// <returns>Completion of all pending requests.</returns>
    internal async Task StopAsync()
    {
        lock (_gate)
        {
            Save(_profile with { Address = string.Empty, Port = 0 });
        }

        await EndAsync().ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Lists local interfaces usable by phones.</summary>
    /// <returns>Available addresses.</returns>
    private static string[] LocalAddresses()
    {
        HashSet<string> items = [IPAddress.Loopback.ToString()];
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            foreach (var item in adapter.GetIPProperties().UnicastAddresses)
            {
                var address = item.Address.ToString();
                if (MobileTransport.IsPrivate(address))
                {
                    _ = items.Add(address);
                }
            }
        }

        return [.. items];
    }

    /// <summary>Opens the endpoint and transfers ownership to the listener loop.</summary>
    /// <param name="address">Selected interface.</param>
    /// <param name="port">Requested port.</param>
    /// <returns>Bound socket and pinned identity.</returns>
    private (TcpListener Listener, X509Certificate2 Certificate) Bind(string address, int port)
    {
        PrivateFile.CreateFolder(_folder);
        var listener = new TcpListener(IPAddress.Parse(address), port) { ExclusiveAddressUse = true };
        var certificate = NodeCertificate.Load(new(_folder));
        try
        {
            listener.Start(Capacity);
            _fingerprint = CertificatePin.GetFingerprint(certificate);
            Save(_profile with { Address = address, Port = ((IPEndPoint)listener.LocalEndpoint).Port });
            return (listener, certificate);
        }
        catch
        {
            listener.Dispose();
            certificate.Dispose();
            throw;
        }
    }

    /// <summary>Stops in-memory activity without removing the owner's saved choice.</summary>
    /// <returns>Completion of shutdown.</returns>
    private async Task EndAsync()
    {
        CancellationTokenSource? stop;
        lock (_gate)
        {
            stop = _stop;
            _stop = null;
            _offer = null;
            Expires = DateTimeOffset.MinValue;
        }

        if (stop is null)
        {
            return;
        }

        await stop.CancelAsync().ConfigureAwait(false);
        await _work.ConfigureAwait(false);
        stop.Dispose();
    }

    /// <summary>Restores the private mobile profile and optional listener.</summary>
    private void RestoreAccess()
    {
        if (!File.Exists(_path))
        {
            return;
        }

        try
        {
            _profile = JsonSerializer.Deserialize(PrivateFile.Read(_path), MobileProfileJson.Default.MobileProfile) ?? new();
            if (_profile.FirebaseServiceAccountPath.Length > 0)
            {
                var previous = _push;
                _push = new(_pushDefaults with { GoogleKeyPath = _profile.FirebaseServiceAccountPath });
                previous.Dispose();
            }

            if (_profile.Address.Length > 0)
            {
                Start(_profile.Address, _profile.Port);
            }
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or SocketException
            or ArgumentException or System.Security.Cryptography.CryptographicException)
        {
            AlertStatus = "Could not restore mobile access. Check the saved address and private profile.";
        }
    }

    /// <summary>Atomically commits a profile before publishing the change.</summary>
    /// <param name="profile">New settings.</param>
    private void Save(MobileProfile profile)
    {
        PrivateFile.Write(_path, JsonSerializer.SerializeToUtf8Bytes(profile, MobileProfileJson.Default.MobileProfile));
        _profile = profile;
    }
}
