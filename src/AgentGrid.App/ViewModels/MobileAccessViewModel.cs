// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services.Mobile;
using AgentGrid.Core.Mobile;
using Avalonia.Media.Imaging;

namespace AgentGrid.App.ViewModels;

/// <summary>Edits explicit mobile listener and device permissions.</summary>
internal sealed class MobileAccessViewModel : ViewModel
{
    /// <summary>Address reserved for same-computer pairing tests.</summary>
    private const string Loopback = "127.0.0.1";

    /// <summary>The normal mobile listener port.</summary>
    private const int DefaultPort = 47_831;

    /// <summary>The Master-owned listener.</summary>
    private readonly MobileHost _host;

    /// <summary>Provides the ticket expiry clock.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Initializes a new instance of the <see cref="MobileAccessViewModel"/> class.</summary>
    /// <param name="host">The Master-owned listener.</param>
    /// <param name="clock">Optional expiry clock.</param>
    internal MobileAccessViewModel(MobileHost host, TimeProvider? clock = null)
    {
        _host = host;
        AppleSetup = host.AppleSetup;
        _clock = clock ?? TimeProvider.System;
        Addresses = MobileHost.Addresses;
        var fallback = Addresses.Length > 0 ? Addresses[0] : Loopback;
        Address = host.Address.Length > 0 ? host.Address : fallback;
        Port = (host.Port > 0 ? host.Port : DefaultPort).ToString(CultureInfo.InvariantCulture);
        Refresh();
    }

    /// <summary>Gets available local private IPv4 interfaces.</summary>
    public string[] Addresses { get; }

    /// <summary>Gets or sets the interface to expose.</summary>
    public string Address { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets or sets the listener port.</summary>
    public string Port { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets whether the listener is enabled.</summary>
    public bool Enabled => _host.Enabled;

    /// <summary>Gets whether the active listener is restricted to this computer.</summary>
    public bool IsLocalOnly => Enabled && _host.Address == Loopback;

    /// <summary>Gets whether a pairing ticket can be created.</summary>
    public bool CanOffer => Enabled && (!IsLocalOnly || AllowLocalTesting);

    /// <summary>Gets or sets explicit consent to create same-computer testing tickets.</summary>
    public bool AllowLocalTesting
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            if (!value && IsLocalOnly && HasTicket)
            {
                Cancel();
            }

            Raise(nameof(CanOffer));
        }
    }

    /// <summary>Gets guidance for the active listener even when settings are scrolled out of view.</summary>
    public string PairingTarget
    {
        get
        {
            if (!Enabled)
            {
                return "Pair a device";
            }

            return _host.Address == Loopback
                ? "Local testing only · 127.0.0.1 cannot connect a real phone. Stop the listener, choose a Tailscale or LAN IPv4 address, then enable it and create a new ticket."
                : $"Pair with {_host.Address}:{_host.Port}";
        }
    }

    /// <summary>Gets guidance for the currently displayed invitation.</summary>
    public string ScanInstructions => _host.Address == Loopback
        ? "This ticket only works on this computer. Cancel it and change the listener address to connect a phone."
        : "Scan in AgentGrid on your phone. Use the same Tailscale tailnet for a Tailscale address, or the same trusted LAN for a LAN address. Keep the code and ticket private.";

    /// <summary>Gets paired devices.</summary>
    public MobileDevice[] Devices { get; private set; } = [];

    /// <summary>Gets whether there are no paired devices.</summary>
    public bool IsEmpty => Devices.Length == 0;

    /// <summary>Gets or sets the device selected for revocation.</summary>
    public MobileDevice? SelectedDevice
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(CanRevoke));
            }
        }
    }

    /// <summary>Gets whether revocation is available.</summary>
    public bool CanRevoke => SelectedDevice is not null;

    /// <summary>Gets or sets permission to inspect changed files and diffs.</summary>
    public bool MayReview { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets or sets permission to answer approvals.</summary>
    public bool MayAnswer { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets or sets permission to queue follow-ups.</summary>
    public bool MayQueue { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets or sets permission for generic push notifications.</summary>
    public bool Alerts { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] set => Set(ref field, value); }

    /// <summary>Gets or sets whether the owner explicitly revealed this ticket.</summary>
    public bool RevealTicket
    {
        get;
        set
        {
            value &= HasTicket;
            if (!Set(ref field, value))
            {
                return;
            }

            UpdateQr(value);
        }
    }

    /// <summary>Gets the locally generated image only while the owner reveals the ticket.</summary>
    public Bitmap? TicketQr { get; private set => Set(ref field, value); }

    /// <summary>Gets the current one-time connection ticket.</summary>
    public string Ticket { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether a live connection ticket can be copied.</summary>
    public bool HasTicket => Ticket.Length > 0 && _host.Expires > _clock.GetUtcNow() && _host.IsCurrentOffer(Ticket);

    /// <summary>Gets the ticket expiry in local time.</summary>
    public string Expiry => HasTicket ? $"One use · expires {_host.Expires.ToLocalTime():t}" : string.Empty;

    /// <summary>Gets action feedback.</summary>
    public string Status { get; [MethodImpl(MethodImplOptions.AggressiveInlining)] private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the Apple setup snapshot when the editor opens.</summary>
    public string AppleSetup { get; }

    /// <summary>Gets the active Android setup status.</summary>
    public string AndroidSetup => _host.AndroidSetup;

    /// <summary>Gets the selected local override without exposing credential contents.</summary>
    public string FirebasePath => _host.FirebaseServiceAccountPath;

    /// <summary>Gets whether a locally selected Firebase override can be cleared.</summary>
    public bool HasFirebaseOverride => FirebasePath.Length > 0;

    /// <summary>Gets whether the selected provider configuration is being updated.</summary>
    public bool FirebaseBusy { get; private set => Set(ref field, value); }

    /// <summary>Gets the latest registration or delivery status.</summary>
    public string AlertStatus => _host.AlertStatus;

    /// <summary>Validates and selects a local Firebase credential, or clears the local override.</summary>
    /// <param name="path">The selected local path, or empty to use startup environment configuration.</param>
    /// <returns>The provider update.</returns>
    internal async Task ConfigureFirebaseAsync(string path)
    {
        if (FirebaseBusy)
        {
            return;
        }

        FirebaseBusy = true;
        try
        {
            await _host.ConfigureFirebaseAsync(path);
            Status = path.Length > 0
                ? "Firebase file validated. New alerts use it immediately. Delivery has not been tested."
                : "Local Firebase selection cleared. Startup environment configuration applies again.";
        }
        catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException
            or ArgumentException or InvalidOperationException or KeyNotFoundException or System.Security.Cryptography.CryptographicException)
        {
            Status = "Could not select Firebase credentials. Choose a readable local service-account JSON file with a project ID, client email and RSA private key.";
        }
        finally
        {
            FirebaseBusy = false;
            Refresh();
        }
    }

    /// <summary>Reports an unavailable or nonlocal picker result without disclosing its contents.</summary>
    internal void ReportFirebasePickerUnavailable() => Status = "Choose a local Firebase service-account JSON file on this Master.";

    /// <summary>Enables the selected interface after validating the port.</summary>
    internal void Start()
    {
        if (!int.TryParse(Port, CultureInfo.InvariantCulture, out var port) || port is < 1 or > System.Net.IPEndPoint.MaxPort)
        {
            Status = "Enter a port between 1 and 65535.";
            return;
        }

        try
        {
            _host.Start(Address, port);
            AllowLocalTesting = false;
            Status = _host.Address == Loopback ? "Local testing only: this listener cannot connect a real phone." : "Mobile listener enabled. Generate a ticket to pair a device.";
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.IO.IOException or System.Net.Sockets.SocketException)
        {
            Status = error.Message;
        }

        Refresh();
    }

    /// <summary>Stops access and clears the displayed ticket.</summary>
    /// <returns>The stop operation.</returns>
    internal async Task StopAsync()
    {
        RevealTicket = false;
        try
        {
            await _host.StopAsync();
            Ticket = string.Empty;
            AllowLocalTesting = false;
            Status = "Mobile listener stopped. Select the Master’s reachable IPv4 address, then enable the listener again.";
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            Status = $"Could not stop mobile access: {error.Message}";
        }

        Refresh();
    }

    /// <summary>Creates a one-time ticket for the explicitly selected permissions.</summary>
    internal void Offer()
    {
        if (!Enabled)
        {
            Status = "Enable the listener before generating a pairing ticket.";
            return;
        }

        if (!CanOffer)
        {
            Status = "127.0.0.1 cannot connect a real phone. Change the listener address, or explicitly allow local testing.";
            return;
        }

        try
        {
            RevealTicket = false;
            Ticket = _host.Offer(MayReview, MayAnswer, MayQueue, Alerts);
            Status = "Keep this ticket private. Cancel it to change permissions.";
        }
        catch (InvalidOperationException error)
        {
            Status = error.Message;
        }

        Refresh();
    }

    /// <summary>Invalidates the outstanding ticket immediately.</summary>
    internal void Cancel()
    {
        RevealTicket = false;
        _host.CancelOffer();
        Ticket = string.Empty;
        Status = "Pairing ticket cancelled.";
        Refresh();
    }

    /// <summary>Revokes the selected device by its stable identifier.</summary>
    internal void Revoke()
    {
        if (SelectedDevice is not { } device)
        {
            return;
        }

        try
        {
            _host.Revoke(device.Id);
            SelectedDevice = null;
            Status = "Device access revoked.";
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            Status = $"Could not revoke device access: {error.Message}";
        }

        Refresh();
    }

    /// <summary>Refreshes public state and removes expired or consumed tickets.</summary>
    internal void Refresh()
    {
        var previous = Devices.Length;
        var devices = _host.Devices;
        if (!Devices.AsSpan().SequenceEqual(devices))
        {
            var selected = SelectedDevice;
            Devices = devices;
            Raise(nameof(Devices));
            Raise(nameof(IsEmpty));
            SelectedDevice = selected is null ? null : Array.Find(devices, device => device.Id == selected.Id);
        }

        if (!HasTicket)
        {
            RevealTicket = false;
            if (Ticket.Length > 0)
            {
                Status = Devices.Length > previous ? "Device paired." : "Ticket expired or used.";
            }

            Ticket = string.Empty;
        }

        foreach (var name in new[]
        {
            nameof(Enabled), nameof(IsLocalOnly), nameof(CanOffer), nameof(PairingTarget),
            nameof(ScanInstructions), nameof(HasTicket), nameof(Expiry), nameof(AlertStatus),
            nameof(AndroidSetup), nameof(FirebasePath), nameof(HasFirebaseOverride),
        })
        {
            Raise(name);
        }
    }

    /// <summary>Reports clipboard availability without disclosing the ticket.</summary>
    /// <param name="copied">Whether the clipboard accepted the ticket.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void ReportCopy(bool copied) => Status = copied ? "Pairing ticket copied." : "Clipboard is unavailable.";

    /// <summary>Disposes the previous code and keeps manual pairing available if scanning fails.</summary>
    /// <param name="value">Whether to show the ticket.</param>
    private void UpdateQr(bool value)
    {
        var previous = TicketQr;
        TicketQr = value ? MobilePairingQr.Create(Ticket) : null;
        previous?.Dispose();
        if (value && TicketQr is null)
        {
            Status = "The QR code could not be verified. Copy the one-time ticket or create a new one.";
        }
    }
}
