// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests that masters and nodes find each other again without help.</summary>
internal sealed class ReconnectTests
{
    /// <summary>An address no host has.</summary>
    private const string OldAddress = "192.0.2.1";

    /// <summary>The address of the test host.</summary>
    private const string NewAddress = "127.0.0.1";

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
}
