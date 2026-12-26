// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests a master and a node over a real encrypted connection.</summary>
internal sealed class NodeTests
{
    /// <summary>The agents the test node allows.</summary>
    private const int AllowedAgents = 2;

    /// <summary>Less than the time an address has to answer.</summary>
    private static readonly TimeSpan _quick = TimeSpan.FromSeconds(6);

    /// <summary>Limits that are looser than the node's, except for the CPU.</summary>
    private static readonly NodeLimits _requested = new(50, 60, 0, 1, PermissionLevel.Full);

    /// <summary>A node publishes its agents and models, and a run streams back.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RunStreamsBackToTheMaster()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        await Assert.That(master.Catalog[0].Models[0].Id).IsEqualTo(FakeDriver.Model);

        var run = master.Start("héllo");
        await master.ReachAsync(run, RunPhase.Completed);

        await Assert.That(master.Observer.GetText(run)).IsEqualTo("héllo");
        await Assert.That(master.Observer.Session).IsEqualTo("session-1");
        await Assert.That(node.Driver.Requests.ToArray()[0].WorkingDirectory).IsEqualTo(node.Folder);
    }

    /// <summary>An address that does not answer does not hold up the one that does.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SilentAddressIsPassedOver()
    {
        await using var node = new TestNode();
        using var silent = new TcpListener(IPAddress.IPv6Loopback, node.Endpoint.Port);
        silent.Start();
        var startedAt = Stopwatch.GetTimestamp();
        await using var link = await NodeConnector.ConnectAsync(node.Endpoint with { Hosts = ["::1", .. node.Endpoint.Hosts] }, Guid.Empty, CancellationToken.None);
        await Assert.That(Stopwatch.GetElapsedTime(startedAt)).IsLessThan(_quick);
    }

    /// <summary>An approval waits for the master's answer.</summary>
    /// <param name="allow">The answer.</param>
    /// <param name="expected">What the agent then says.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true, "allowed")]
    [Arguments(false, "denied")]
    internal async Task ApprovalIsAnsweredByTheMaster(bool allow, string expected)
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();

        var run = master.Start(FakeDriver.AskPrompt);
        await master.ReachAsync(run, RunPhase.AwaitingApproval);
        master.Link.ResolveApproval(run, master.Observer.Approval, new(allow, []));
        await master.ReachAsync(run, RunPhase.Completed);

        await Assert.That(master.Observer.GetText(run)).IsEqualTo(expected);
    }

    /// <summary>The node refuses more access than its owner allows.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NodeRefusesMoreAccessThanItsOwnerAllows()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();

        var run = master.Start("hello", PermissionLevel.Full);
        await master.ReachAsync(run, RunPhase.Failed);

        await Assert.That(master.Observer.GetMessage(run)).Contains("at most AutoEdit");
        await Assert.That(node.Driver.Requests).IsEmpty();
    }

    /// <summary>A master can tighten limits but not loosen them, and never changes the node's own settings.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MasterOnlyTightensLimits()
    {
        await using var node = new TestNode();
        var before = await File.ReadAllTextAsync(node.Store.SettingsPath);
        var token = Secrets.CreateToken();
        node.Store.SaveMasters([new("Other", Secrets.Hash(token), DateTimeOffset.UnixEpoch)]);
        await using var master = new TestMaster(node.Endpoint with { Token = token });
        await Wait.UntilAsync(() => master.Limits is not null);

        master.Link.SetLimits(_requested);
        await Wait.UntilAsync(() => master.Limits?.MaxCpuPercent == _requested.MaxCpuPercent);

        await Assert.That(master.Limits!.MaxAgents).IsEqualTo(AllowedAgents);
        await Assert.That(master.Limits!.MaxPermission).IsEqualTo(PermissionLevel.AutoEdit);
        await Assert.That(await File.ReadAllTextAsync(node.Store.SettingsPath)).IsEqualTo(before);
    }

    /// <summary>The owner's own master can allow more, also after another master has allowed less, and the choice outlives a restart.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OwnerLoosensLimits()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Limits is not null);
        master.Link.SetLimits(_requested with { MaxPermission = PermissionLevel.ReadOnly });
        await Wait.UntilAsync(() => master.Limits?.MaxPermission == PermissionLevel.ReadOnly);

        master.Link.SetLimits(_requested);
        await Wait.UntilAsync(() => master.Limits == _requested);
        await Assert.That(node.Store.LoadSettings().Limits).IsEqualTo(_requested);

        await node.RestartAsync();
        await using var next = new TestMaster(node.Endpoint);
        await next.ReadyAsync();
        var run = next.Start("hello", PermissionLevel.Full);
        await next.ReachAsync(run, RunPhase.Completed);
        await Assert.That(next.Limits).IsEqualTo(_requested);
    }

    /// <summary>Extra runs wait, cancelled runs stop, and room is reused.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExtraRunsWaitForRoom()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        await Wait.UntilAsync(() => master.Status.Capacity > 0);

        var first = master.Start(FakeDriver.WaitPrompt);
        var second = master.Start(FakeDriver.WaitPrompt);
        var third = master.Start("done");
        await Wait.UntilAsync(() => master.Status is { Running: AllowedAgents, Queued: 1 });
        await Assert.That(master.Observer.GetPhase(third)).IsEqualTo(RunPhase.Queued);

        master.Link.CancelRun(first);
        await master.ReachAsync(first, RunPhase.Cancelled);
        await master.ReachAsync(third, RunPhase.Completed);
        await Assert.That(master.Observer.GetPhase(second)).IsEqualTo(RunPhase.Running);
    }

    /// <summary>A master that reconnects gets the events it missed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReconnectingMasterReplaysRuns()
    {
        await using var node = new TestNode();
        Guid run;
        await using (var first = new TestMaster(node.Endpoint))
        {
            await first.ReadyAsync();
            run = first.Start("remember me");
            await first.ReachAsync(run, RunPhase.Completed);
        }

        await using var second = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => second.Observer.Listed.Length == 1);
        await Assert.That(second.Link.AttachRun(run, 0)).IsTrue();
        await second.ReachAsync(run, RunPhase.Completed);

        await Assert.That(second.Observer.GetText(run)).IsEqualTo("remember me");
    }

    /// <summary>A pairing code works once.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PairingCodeWorksOnce()
    {
        await using var node = new TestNode();
        var ticket = PairingTicket.Create(["no-such-computer.invalid", "::1", .. node.Endpoint.Hosts], node.Endpoint.Port, node.Endpoint.Fingerprint);
        NodeAuthority.Offer(node.Store, TimeProvider.System, ticket.Code);

        var (acceptance, host) = await NodeConnector.PairAsync(ticket, CancellationToken.None);
        await Assert.That(host).IsEqualTo(node.Endpoint.Hosts[0]);
        await using var master = new TestMaster(node.Endpoint with { Token = acceptance.Token });
        await master.ReadyAsync();

        await Assert.That(async () => await NodeConnector.PairAsync(ticket, CancellationToken.None))
            .Throws<System.Security.Authentication.AuthenticationException>();
    }

    /// <summary>Only the user of a computer gets past its limits. A paired computer that claims the same waits.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OnlyTheOwnerPassesTheLimits()
    {
        await using var node = new TestNode(FakeSampler.Exhausted, "Busy");
        var ticket = PairingTicket.Create(node.Endpoint.Hosts, node.Endpoint.Port, node.Endpoint.Fingerprint);
        NodeAuthority.Offer(node.Store, TimeProvider.System, ticket.Code);
        var (acceptance, _) = await NodeConnector.PairAsync(ticket, CancellationToken.None);
        await using var owner = new TestMaster(node.Endpoint) { MasterHostId = node.Settings.Id };
        await using var guest = new TestMaster(node.Endpoint with { Token = acceptance.Token }) { MasterHostId = node.Settings.Id };
        await owner.ReadyAsync();
        await guest.ReadyAsync();
        await Wait.UntilAsync(() => owner.Status is { MaxAgents: > 0, Capacity: 0 });

        var waiting = guest.Start("later");
        await guest.ReachAsync(waiting, RunPhase.Queued);
        await owner.ReachAsync(owner.Start("now"), RunPhase.Completed);
        await Assert.That(guest.Observer.GetPhase(waiting)).IsEqualTo(RunPhase.Queued);
        await Assert.That(owner.Status.MaxAgents).IsEqualTo(node.Settings.Limits.MaxAgents);
    }

    /// <summary>A master never talks to a node with another certificate but goes on looking for the right one, and a node refuses an unknown master.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StrangersAreRefused()
    {
        await using var node = new TestNode();
        await using var wrongPin = new TestMaster(node.Endpoint with { Fingerprint = new('0', node.Endpoint.Fingerprint.Length) });
        await using var wrongToken = new TestMaster(node.Endpoint with { Token = "guess" });

        await Wait.UntilAsync(() => wrongPin.State.Reason?.Contains("Another computer answers", StringComparison.Ordinal) == true && wrongToken.State.State == LinkState.Refused);

        await Assert.That(wrongPin.State.State).IsNotEqualTo(LinkState.Online);
        await Assert.That(wrongPin.Catalog).IsEmpty();
        await Assert.That(wrongToken.State.Reason).Contains("not paired");
    }

    /// <summary>Only one process can run a node.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SecondNodeDoesNotStart()
    {
        await using var node = new TestNode();
        await Assert.That(NodeHost.TryStart(node.Folder, [node.Driver])).IsNull();
    }
}
