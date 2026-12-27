// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using ReactiveUI.Primitives;

namespace AgentGrid.Tests;

/// <summary>Tests the private network and the steps that connect two computers.</summary>
internal sealed class NetworkTests
{
    /// <summary>Another address that Windows and Linux have for themselves.</summary>
    private const string SecondAddress = "127.0.0.2";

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

    /// <summary>A computer that does not have the chosen address when it starts reaches its own node anyway, and masters reach it once the address is there.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingAddressIsUsedLater()
    {
        int port;
        using (var free = new TcpListener(IPAddress.Loopback, 0))
        {
            free.Start();
            port = ((IPEndPoint)free.LocalEndpoint).Port;
        }

        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var settings = new NodeSettings { Name = "Host", DefaultFolder = folder.Path, Port = port, Address = "203.0.113.7" };
        store.SaveSettings(settings);
        await using var node = NodeHost.TryStart(folder.Path, [new FakeDriver()], sampler: new FakeSampler())!;
        await Assert.That(node.IsAtChosenAddress).IsFalse();
        await Assert.That(await NodeHost.CheckAsync(folder.Path)).Contains(settings.Address);
        await using var master = new TestMaster(node.Endpoint);
        string[] addresses = [];
        using var subscription = master.Link.Identity.Subscribe(value => addresses = value?.Addresses ?? addresses);
        await Wait.UntilAsync(() => master.State.State == LinkState.Online && addresses.Length > 0);

        // It is still the right one when the computer is back in that network.
        await Assert.That(addresses[0]).IsEqualTo(settings.Address);
        if (OperatingSystem.IsMacOS())
        {
            return;
        }

        // Only Windows and Linux have more than one address for themselves.
        var second = IPAddress.Parse(SecondAddress);
        store.SaveSettings(settings with { Address = second.ToString() });
        await Wait.UntilAsync(() => node.IsAtChosenAddress);
        await Assert.That(CanConnect(second, port)).IsTrue();
    }

    /// <summary>Strangers in the network who only hold connections open do not keep the programs of this computer away from its node.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StrangersDoNotBlockThisComputer()
    {
        const int Strangers = 70;
        Skip.When(OperatingSystem.IsMacOS(), "A Mac has only one address for itself.");
        using var folder = new TestFolder();
        new NodeStore(folder.Path).SaveSettings(new() { Name = "Host", DefaultFolder = folder.Path, Port = 0 });
        await using var node = NodeHost.TryStart(folder.Path, [new FakeDriver()], sampler: new FakeSampler())!;
        var strangers = new List<Socket>();
        try
        {
            for (var stranger = 0; stranger < Strangers; stranger++)
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                strangers.Add(socket);
                socket.Bind(new IPEndPoint(IPAddress.Parse(SecondAddress), 0));
                await socket.ConnectAsync(IPAddress.Loopback, node.Endpoint.Port);
            }

            await using var channel = await HostFinder.FindAsync(node.Endpoint, CancellationToken.None);
            await Assert.That(channel.Stream.IsAuthenticated).IsTrue();
        }
        finally
        {
            strangers.ForEach(static socket => socket.Dispose());
        }
    }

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
        await Assert.That(CanConnect(IPAddress.Loopback, node.Endpoint.Port)).IsTrue();

        // Only Windows and Linux have more than one address for themselves.
        if (!OperatingSystem.IsMacOS())
        {
            var second = IPAddress.Parse(SecondAddress);
            node.Store.SaveSettings(node.Settings with { Address = second.ToString() });
            await Wait.UntilAsync(() => CanConnect(second, node.Endpoint.Port));
            await Assert.That(CanConnect(IPAddress.Loopback, node.Endpoint.Port)).IsFalse();
        }

        // Other systems may ask whether the test may be reached from outside.
        if (OperatingSystem.IsLinux())
        {
            node.Store.SaveSettings(node.Settings with { Address = IPAddress.Any.ToString() });
            await Wait.UntilAsync(() => CanConnect(IPAddress.Loopback, node.Endpoint.Port));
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
        await Assert.That(steps.Network.CanInstall).IsTrue();
        await Assert.That(steps.CanGoOn).IsFalse();
        await steps.Network.InstallAsync();
        await Assert.That(steps.Network.CanSignIn).IsTrue();
        await steps.Network.SignInAsync();
        await Assert.That(steps.CanGoOn).IsTrue();
        await Assert.That(steps.Network.Message).Contains(FakeTailnet.Name);

        await steps.NextAsync();
        await Assert.That(PairingTicket.TryParse(steps.Code, out var ticket)).IsTrue();
        await Assert.That(ticket!.Hosts).Contains(FakeTailnet.Address).And.HasSingleItem();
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

    /// <summary>Finds out whether a port is open.</summary>
    /// <param name="address">The address.</param>
    /// <param name="port">Its port.</param>
    /// <returns><see langword="true"/> when something listens there.</returns>
    private static bool CanConnect(IPAddress address, int port)
    {
        using var client = new TcpClient(address.AddressFamily);
        try
        {
            client.Connect(address, port);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
