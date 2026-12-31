// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Mobile;
using AgentGrid.Core.Security;

namespace AgentGrid.Mobile.Views;

/// <summary>Pairs and switches between independent Master workspaces.</summary>
internal sealed partial class PhoneView
{
    /// <summary>Formats only the visible endpoint, never the device credential.</summary>
    /// <param name="master">An authenticated Master.</param>
    /// <returns>The private address and listener port.</returns>
    private static string Address(MobileEndpoint master) => $"{master.Host}:{master.Port}";

    /// <summary>Shows the current destination or the compact Master picker.</summary>
    /// <returns>Whether the picker replaces the task screen.</returns>
    private bool MasterSelector()
    {
        var masters = _session.Masters;
        _body.Children.Add(Action($"Master · {Address(masters[0])}", PhoneAction.Master, ToggleMasterPicker));
        _status.Text = $"{_session.Status} · {_session.Pending} pending";
        _body.Children.Add(_status);
        if (!_choosingMaster)
        {
            return false;
        }

        foreach (var master in masters.AsSpan(1))
        {
            var device = master.DeviceId;
            _body.Children.Add(Action($"Switch to {Address(master)}", PhoneAction.Master, () => Run(token => SwitchAsync(device, token))));
        }

        _body.Children.Add(Action("Add Master", PhoneAction.AddMaster, () =>
        {
            _addingMaster = true;
            Render();
        }));
        _body.Children.Add(Action("Back to tasks", PhoneAction.Back, CancelPairing));
        return true;
    }

    /// <summary>Waits for refresh cleanup before exposing picker actions that need the same operation gate.</summary>
    private void ToggleMasterPicker()
    {
        if (Volatile.Read(ref _busy) != 0)
        {
            _masterPickerQueued = !_masterPickerQueued;
            _cancelPoll?.Invoke();
            return;
        }

        _settingsOpen = false;
        _choosingMaster = !_choosingMaster;
        _confirmDiscard = false;
        _confirmForget = false;
        Render();
    }

    /// <summary>Restores the existing workspace without redeeming a ticket.</summary>
    private void CancelPairing()
    {
        _addingMaster = false;
        _choosingMaster = false;
        _scanned = null;
        _ticket.Text = string.Empty;
        Render();
    }

    /// <summary>Changes the selected workspace before connecting to it.</summary>
    /// <param name="device">Local registration belonging to the chosen Master.</param>
    /// <param name="token">View lifetime.</param>
    /// <returns>The new workspace refresh.</returns>
    private Task SwitchAsync(string device, CancellationToken token)
    {
        SelectTask(Guid.Empty);
        _session.SelectMaster(device);
        ShowPairing();
        return RefreshAsync(token);
    }

    /// <summary>Reads a single private ticket and displays only its destination for confirmation.</summary>
    /// <param name="token">View lifetime.</param>
    /// <returns>The local camera operation.</returns>
    private async Task ScanAsync(CancellationToken token)
    {
        const int maxLength = 1024;
        var value = await _scan!();
        token.ThrowIfCancellationRequested();
        if (value is null)
        {
            return;
        }

        if (value.Length > maxLength || !PairingTicket.TryParse(value, out var ticket) || !MobileTransport.IsPrivate(ticket.Host)
            || ticket.Hosts.Length != 1 || ticket.Port is < 1 or > System.Net.IPEndPoint.MaxPort)
        {
            _scanned = null;
            Render();
            _status.Text = "Scan the pairing QR code in AgentGrid's Mobile devices window.";
            return;
        }

        if (RejectLocalTicket(ticket.Host))
        {
            return;
        }

        _ticket.Text = string.Empty;
        _scanned = value;
        if (string.IsNullOrWhiteSpace(_name.Text))
        {
            _name.Text = "My phone";
        }

        Render();
        _status.Text = $"Pair with {ticket.Host}:{ticket.Port}? Check the address before continuing.";
    }

    /// <summary>Redeems a manually entered or scanned ticket after confirmation.</summary>
    /// <param name="token">View lifetime.</param>
    /// <returns>Pairing and the first task refresh.</returns>
    private async Task PairAsync(CancellationToken token)
    {
        var value = _scanned ?? _ticket.Text ?? string.Empty;
        if (PairingTicket.TryParse(value, out var ticket) && RejectLocalTicket(ticket.Host))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_name.Text))
        {
            _status.Text = "Enter a name for this device.";
            return;
        }

        SelectTask(Guid.Empty);
        await _session.PairAsync(value, _name.Text, token);
        ShowPairing();
        await RefreshAsync(token);
    }
}
