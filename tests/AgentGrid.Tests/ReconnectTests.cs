// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using ReactiveUI.Primitives;

namespace AgentGrid.Tests;

/// <summary>Tests that masters and nodes find each other again without help.</summary>
internal sealed class ReconnectTests
{
    /// <summary>An address no host has.</summary>
    private const string OldAddress = "192.0.2.1";

    /// <summary>The address of the test host.</summary>
    private const string NewAddress = "127.0.0.1";

    /// <summary>More time than a host needs to notice changed settings.</summary>
    private static readonly TimeSpan _longerThanChange = TimeSpan.FromSeconds(3);

    /// <summary>A lost connection comes back by itself, also after the node was started again.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task LostConnectionComesBack()
    {
        await using var grid = await TestGrid.StartAsync("North");
        var node = grid.Nodes[0];
        await using var master = new TestMaster(node.Endpoint with { Port = node.Relay.Port });
        await master.ReadyAsync();

        node.Relay.Cut();
        await Wait.UntilAsync(() => master.State.State == LinkState.Offline);
        node.Relay.Restore();
        await Wait.UntilAsync(() => master.State.State == LinkState.Online);

        var run = master.Start("hello again");
        await master.ReachAsync(run, RunPhase.Completed);
    }

    /// <summary>A host that got another address is found under one of the others it is known by.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task HostIsFoundAtItsNewAddress()
    {
        await using var node = new TestNode();
        var saved = new SavedHost(node.Settings.Id, "Moved", OldAddress, node.Endpoint.Port, node.Endpoint.Fingerprint, node.Endpoint.Token) { Addresses = [OldAddress, NewAddress] };
        await Assert.That(saved.ToEndpoint().Hosts).IsEquivalentTo([OldAddress, NewAddress]);
        await using var master = new TestMaster(saved.ToEndpoint());
        await master.ReadyAsync();
    }

    /// <summary>A host that nobody could reach is tried at once when its new address is known.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task NewAddressIsTriedAtOnce()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint with { Hosts = [] });
        await Wait.UntilAsync(() => master.State.Reason?.Contains("only accepts connections from its own machine", StringComparison.Ordinal) == true);
        master.Link.Move(node.Endpoint);
        await master.ReadyAsync();
        await Assert.That(master.Link.Host).IsEqualTo(NewAddress);
    }

    /// <summary>What keeps a host from being reached is explained.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task FailureIsExplained()
    {
        await using var node = new TestNode();
        var other = node.Endpoint with { Fingerprint = new('A', node.Endpoint.Fingerprint.Length) };
        await Assert.That(await ExplainAsync(other)).Contains("Another computer answers at 127.0.0.1");
        await Assert.That(await ExplainAsync(other with { Token = string.Empty })).Contains("Create a new code there");

        using var silent = new TcpListener(IPAddress.Loopback, 0);
        silent.Start();
        var port = ((IPEndPoint)silent.LocalEndpoint).Port;
        silent.Stop();
        await Assert.That(await ExplainAsync(node.Endpoint with { Port = port })).Contains("no AgentGrid node accepts connections");
        await Assert.That(await ExplainAsync(node.Endpoint with { Hosts = ["name.invalid"] })).Contains("No computer with the name");
    }

    /// <summary>A master learns the addresses of a host while it is connected.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task NewAddressesReachTheMaster()
    {
        Skip.Unless(OperatingSystem.IsLinux(), "Other systems may ask the user whether the test may be reached from the network.");
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        string[] addresses = [];
        using var subscription = master.Link.Identity.Subscribe(value => addresses = value?.Addresses ?? addresses);
        await Assert.That(addresses).IsEmpty();
        node.Store.SaveSettings(node.Settings with { Address = NodeSettings.AnyAddress });
        await Wait.UntilAsync(() => addresses.Length > 0);
        await Assert.That(master.State.State).IsEqualTo(LinkState.Online);
    }

    /// <summary>A host that cannot use its new address at once uses it later, and the master hears about it.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task BusyAddressIsUsedLater()
    {
        Skip.Unless(OperatingSystem.IsLinux(), "Other systems may ask the user whether the test may be reached from the network.");
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        string[] addresses = [];
        using var subscription = master.Link.Identity.Subscribe(value => addresses = value?.Addresses ?? addresses);
        using (var other = new TcpListener(IPAddress.Parse("127.0.0.2"), node.Endpoint.Port))
        {
            other.Start();
            node.Store.SaveSettings(node.Settings with { Address = NodeSettings.AnyAddress });
            await Task.Delay(_longerThanChange);
            await Assert.That(addresses).IsEmpty();
        }

        await Wait.UntilAsync(() => addresses.Length > 0);
        await Assert.That(master.State.State).IsEqualTo(LinkState.Online);
    }

    /// <summary>Two masters may know different addresses of a host, and a master that repeats itself changes nothing.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task AddressesOfAllMastersAreUsed()
    {
        using var folder = new TestFolder();
        var grid = new GridDirectory(new(folder.Path));
        var member = new GridMember(Guid.NewGuid(), "South", [OldAddress], 1, "f", "t", "h");
        grid.Set("first", [member]);
        grid.Set("second", [member with { Addresses = [NewAddress] }]);
        await Assert.That(grid.ListMembers()).HasSingleItem();
        await Assert.That(grid.ListMembers()[0].Addresses).IsEquivalentTo([OldAddress, NewAddress]);

        // A host that was set up again has another certificate, so the old addresses are not joined with the new ones.
        grid.Set("second", [member with { Addresses = [NewAddress], Fingerprint = "g" }]);
        await Assert.That(grid.ListMembers()[0].Addresses).HasSingleItem();
    }

    /// <summary>A host that two masters use is known as one that also works for the first, whichever of its secrets it shows.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task HostOfTwoMastersIsRecognized()
    {
        const string Local = "local";
        const string Theirs = "theirs";
        using var folder = new TestFolder();
        var grid = new GridDirectory(new(folder.Path));
        var member = new GridMember(Guid.NewGuid(), "South", [OldAddress], 1, "f", "t", "own");
        grid.Set(Local, [member]);
        grid.Set("paired", [member with { TrustHash = Theirs }, member with { HostId = Guid.NewGuid(), TrustHash = "stranger" }]);
        await Assert.That(grid.IsShared(Local, "own")).IsTrue();
        await Assert.That(grid.IsShared(Local, Theirs)).IsTrue();
        await Assert.That(grid.IsShared(Local, "stranger")).IsFalse();
        await Assert.That(grid.IsShared("nobody", Theirs)).IsFalse();
    }

    /// <summary>Hosts that were saved before AgentGrid remembered more than one address still work.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task OlderHostsStillLoad()
    {
        using var folder = new TestFolder();
        await File.WriteAllTextAsync(
            Path.Combine(folder.Path, "master.json"),
            """{"Hosts":[{"Id":"5b2c5b54-6d05-4a7a-9d6b-0b7f2f0f3f11","Name":"Old","Address":"192.0.2.1","Port":1,"Fingerprint":"f","Token":"t"}]}""");
        var hosts = new MasterStore(folder.Path).Load().Hosts;
        await Assert.That(hosts[0].ToEndpoint().Hosts).IsEquivalentTo([OldAddress]);
    }

    /// <summary>A task that was damaged by a power cut is set aside, and the node starts.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task DamagedTaskDoesNotStopTheNode()
    {
        await using var node = new TestNode();
        var task = Guid.NewGuid();
        _ = node.Store.LoadTasks();
        node.Store.SaveTask(task, [0, 0]);
        await node.RestartAsync();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        await Wait.UntilAsync(() => File.Exists(Path.Combine(node.Folder, "tasks", $"{task:N}.json.damaged")));
    }

    /// <summary>Looks for a host that cannot be found.</summary>
    /// <param name="endpoint">How to reach it.</param>
    /// <returns>Why it cannot be found.</returns>
    private static async Task<string> ExplainAsync(NodeEndpoint endpoint)
    {
        var problem = await Assert.That(async () => await HostFinder.FindAsync(endpoint, CancellationToken.None)).Throws<IOException>();
        return problem!.Message;
    }
}
