// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using Avalonia.Controls;
using Avalonia.Media;

namespace AgentGrid.Mobile.Views;

/// <summary>Explains the private route before the phone redeems a ticket.</summary>
internal sealed partial class PhoneView
{
    /// <summary>Gets a value indicating whether an in-process desktop test can reach a local listener.</summary>
    internal bool AllowLocalPairing { get; init; }

    /// <summary>Gets the optional store adapter for headless verification.</summary>
    internal Func<Uri, Task<bool>>? OpenStore { get; init; }

    /// <summary>Explains setup without exposing the one-use ticket to the store.</summary>
    private void NetworkGuide()
    {
        var ios = OperatingSystem.IsIOS();
        var guide = new StackPanel { Spacing = Size12 };
        guide.Children.Add(Label("Pair over Tailscale", Size17, Accent));
        guide.Children.Add(Label("1. Install Tailscale on both devices. Sign in and connect to the same network.", Size14));
        guide.Children.Add(Action(ios ? "Get Tailscale on the App Store" : "Get Tailscale on Google Play", PhoneAction.NetworkStore, () => Run(OpenTailscaleAsync)));
        guide.Children.Add(Label("2. On the Master, open Mobile devices. Select its Tailscale address (100.x.x.x) and enable the listener.", Size14));
        guide.Children.Add(Label("3. Create a one-use ticket. Scan the QR code here, check the address and tap Pair this device.", Size14));
        guide.Children.Add(Label("On trusted Wi-Fi, you can use the desktop’s private Wi-Fi address instead. Keep the ticket private.", Size14, Muted));
        _body.Children.Add(new Border { Background = Brush.Parse("#18263B"), Padding = new(Size16), CornerRadius = new(Size12), Child = guide });
    }

    /// <summary>Opens a fixed store page only after an explicit tap.</summary>
    /// <param name="token">View lifetime.</param>
    /// <returns>The platform handoff.</returns>
    private async Task OpenTailscaleAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var address = new Uri(OperatingSystem.IsIOS()
            ? "https://apps.apple.com/app/tailscale/id1470499037"
            : "https://play.google.com/store/apps/details?id=com.tailscale.ipn");
        var opened = OpenStore is { } open
            ? await open(address)
            : TopLevel.GetTopLevel(this) is { } root && await root.Launcher.LaunchUriAsync(address);
        if (!opened)
        {
            _status.Text = "Search your app store for Tailscale, then sign in to the same network as the Master.";
        }
    }

    /// <summary>Stops a desktop-only QR or pasted ticket before any network request.</summary>
    /// <param name="host">Parsed ticket address.</param>
    /// <returns>Whether to request a replacement ticket.</returns>
    private bool RejectLocalTicket(string host)
    {
        if (AllowLocalPairing || !IPAddress.TryParse(host, out var address) || !IPAddress.IsLoopback(address))
        {
            return false;
        }

        _scanned = null;
        _ticket.Text = string.Empty;
        Render();
        _status.Text = $"{host} points to this phone. On the Master, open Mobile devices and stop the listener. Select its Tailscale or Wi-Fi address, enable the listener and scan a new ticket.";
        return true;
    }
}
