// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the private network and the steps that connect two computers.</summary>
internal sealed class NetworkTests
{
    /// <summary>Longer than a node needs to notice new settings.</summary>
    private static readonly TimeSpan _settling = TimeSpan.FromSeconds(3);

    /// <summary>The state is read from what Tailscale says.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StatusIsRead()
    {
        var connected = Tailscale.Read("""
            {
              "Version": "1",
              "BackendState": "Running",
              "TailscaleIPs": ["100.1.2.3"],
              "Self": { "ID": "n", "DNSName": "studio.example.ts.net.", "TailscaleIPs": ["fd7a:115c:a1e0::1", "100.101.102.103"], "KeyExpiry": "2027-05-01T10:00:00Z" },
              "Peer": {}
            }
            """u8);
        await Assert.That(connected.State).IsEqualTo(TailnetState.Connected);
        await Assert.That(connected.Name).IsEqualTo(FakeTailnet.Name);
        await Assert.That(connected.Address).IsEqualTo(FakeTailnet.Address);
        await Assert.That(connected.Describe()).Contains("key expiry");

        var signedOut = Tailscale.Read("""{"BackendState":"NeedsLogin","AuthURL":"","Self":{"TailscaleIPs":null},"Peer":null}"""u8);
        await Assert.That(signedOut.State).IsEqualTo(TailnetState.Disconnected);
        await Assert.That(signedOut.Address).IsEmpty();
        await Assert.That(Tailscale.Read("""{"BackendState":"NeedsMachineAuth"}"""u8).State).IsEqualTo(TailnetState.WaitsForApproval);
    }

    /// <summary>Only this machine and the addresses of Tailscale are private.</summary>
    /// <param name="address">The address.</param>
    /// <param name="isPrivate">Whether it is private.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("127.0.0.1", true)]
    [Arguments("100.64.0.1", true)]
    [Arguments("100.127.255.254", true)]
    [Arguments("100.63.0.1", false)]
    [Arguments("100.128.0.1", false)]
    [Arguments("192.168.1.20", false)]
    [Arguments("203.0.113.7", false)]
    internal async Task PrivateAddressesAreKnown(string address, bool isPrivate) =>
        await Assert.That(HostAddresses.IsPrivate(IPAddress.Parse(address))).IsEqualTo(isPrivate);

    /// <summary>The node uses a new address without a restart, keeps the old one when the new one is wrong, and stays connected.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AddressChangesWithoutARestart()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        node.Store.SaveSettings(node.Settings with { Address = "203.0.113.7" });
        await Task.Delay(_settling);
        await ConnectAsync(IPAddress.Loopback, node.Endpoint.Port);

        // Only Windows and Linux have more than one address for themselves.
        if (!OperatingSystem.IsMacOS())
        {
            var second = IPAddress.Parse("127.0.0.2");
            node.Store.SaveSettings(node.Settings with { Address = second.ToString() });
            await Task.Delay(_settling);
            await ConnectAsync(second, node.Endpoint.Port);
        }

        await Assert.That(master.State.State).IsEqualTo(AgentGrid.Core.Client.LinkState.Online);
    }

    /// <summary>The steps install the network, wait for the sign-in and end with a code for this computer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StepsLeadToACode()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        store.SaveSettings(new() { Name = "Host", DefaultFolder = folder.Path });
        var saved = 0;
        var steps = new ConnectViewModel(new FakeTailnet(), folder.Path, () => saved++);
        steps.Open();
        steps.IsHelper = true;
        await steps.NextAsync();
        await steps.NextAsync();
        await Assert.That(steps.IsTailscale).IsTrue();
        await Assert.That(steps.CanInstall).IsTrue();
        await Assert.That(steps.CanGoOn).IsFalse();
        await steps.InstallAsync();
        await Assert.That(steps.CanSignIn).IsTrue();
        await steps.SignInAsync();
        await Assert.That(steps.CanGoOn).IsTrue();
        await Assert.That(steps.Message).Contains(FakeTailnet.Name);

        await steps.NextAsync();
        await Assert.That(PairingTicket.TryParse(steps.Code, out var ticket)).IsTrue();
        await Assert.That(ticket!.Host).IsEqualTo(FakeTailnet.Address);
        await Assert.That(store.LoadSettings().Address).IsEqualTo(NodeSettings.AnyAddress);
        await Assert.That(store.LoadSettings().IsPrivate).IsTrue();
        await Assert.That(saved).IsEqualTo(1);
    }

    /// <summary>Computers in one network skip the private one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LocalNetworkNeedsNoTailscale()
    {
        var steps = new ConnectViewModel(new FakeTailnet(), string.Empty, static () => { }) { IsAnywhere = false };
        steps.Open();
        await steps.NextAsync();
        await steps.NextAsync();
        await Assert.That(steps.IsMasterCode).IsTrue();
        await Assert.That(steps.HasNext).IsFalse();
        await Assert.That(steps.Title).StartsWith("3 of 3");
        steps.Back();
        await Assert.That(steps.IsNetwork).IsTrue();
        steps.Close();
        await Assert.That(steps.IsOpen).IsFalse();
    }

    /// <summary>Checks that something accepts connections.</summary>
    /// <param name="address">The address.</param>
    /// <param name="port">The port.</param>
    /// <returns>A task that fails when nothing does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static async Task ConnectAsync(IPAddress address, int port)
    {
        using var client = new TcpClient(address.AddressFamily);
        await client.ConnectAsync(address, port);
        await Assert.That(client.Connected).IsTrue();
    }
}
