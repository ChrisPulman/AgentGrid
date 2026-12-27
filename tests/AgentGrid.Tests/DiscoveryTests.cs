// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Security.Authentication;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how computers find each other in the local network, how they are followed to a new address, and how they change to Tailscale.</summary>
internal sealed class DiscoveryTests
{
    /// <summary>The address of this computer for itself.</summary>
    private const string Loopback = "127.0.0.1";

    /// <summary>An address of this computer at which nobody listens.</summary>
    private const string Former = "127.0.0.9";

    /// <summary>The address that a router gave a computer first.</summary>
    private const string HomeAddress = "192.168.1.20";

    /// <summary>The address that it has now.</summary>
    private const string NewAddress = "192.168.1.31";

    /// <summary>What a computer is called.</summary>
    private const string Studio = "Studio";

    /// <summary>The bits that four addresses share.</summary>
    private const int SmallNetwork = 30;

    /// <summary>The bits that the addresses of a usual home network share.</summary>
    private const int HomeNetwork = 24;

    /// <summary>The computers in a usual home network.</summary>
    private const int HomeSize = 254;

    /// <summary>A short code is always the same for a pairing code, and forgives how it is typed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ShortCodesAreReadAsPeopleTypeThem()
    {
        var code = ShortCode.From("secret");
        await Assert.That(ShortCode.From("secret")).IsEqualTo(code);
        await Assert.That(ShortCode.From("other")).IsNotEqualTo(code);
        await Assert.That(ShortCode.Read(code)).IsEqualTo(code);
        await Assert.That(ShortCode.Read($" {code.ToLowerInvariant().Replace('-', ' ')} ")).IsEqualTo(code);
        await Assert.That(ShortCode.Read(code[1..])).IsEmpty();
        await Assert.That(ShortCode.Read("0O1I-0O1I")).IsEmpty();

        // The proofs say nothing to a computer with another certificate, and the two sides cannot repeat each other's.
        var (master, host) = ShortCode.Prove(code, "AA");
        await Assert.That(master).IsNotEqualTo(host);
        await Assert.That(ShortCode.Prove(code, "BB").Master).IsNotEqualTo(master);
    }

    /// <summary>A network is asked as a whole when it is small, and otherwise only the neighbors.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RangesKnowTheirNeighbors()
    {
        var home = LocalRange.Create(IPAddress.Parse(HomeAddress), HomeNetwork)!.Value;
        await Assert.That(home.IsLocal()).IsTrue();
        await Assert.That(home.Contains(IPAddress.Parse("192.168.1.99"))).IsTrue();
        await Assert.That(home.Contains(IPAddress.Parse("192.168.2.99"))).IsFalse();
        await Assert.That(home.ListAddresses().Count).IsEqualTo(HomeSize);
        await Assert.That(home.ListAddresses()[0].ToString()).IsEqualTo("192.168.1.1");

        var company = LocalRange.Create(IPAddress.Parse("10.4.7.20"), sizeof(ulong))!.Value;
        await Assert.That(company.Contains(IPAddress.Parse("10.200.0.1"))).IsTrue();
        await Assert.That(company.ListAddresses().Count).IsEqualTo(HomeSize);
        await Assert.That(company.ListAddresses()[0].ToString()).IsEqualTo("10.4.7.1");
        await Assert.That(LocalRange.Create(IPAddress.Parse("203.0.113.7"), HomeNetwork)!.Value.IsLocal()).IsFalse();
        await Assert.That(LocalRange.Create(IPAddress.IPv6Loopback, HomeNetwork)).IsNull();
    }

    /// <summary>A computer that lost its address uses the new one of the same network, and no other.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LostAddressHasASuccessor()
    {
        List<LocalRange> ranges = [LocalRange.Create(IPAddress.Parse("10.0.0.5"), HomeNetwork)!.Value, LocalRange.Create(IPAddress.Parse(NewAddress), HomeNetwork)!.Value];
        await Assert.That(HostAddresses.FindSuccessor(IPAddress.Parse(HomeAddress), ranges)).IsEqualTo(NewAddress);
        await Assert.That(HostAddresses.FindSuccessor(IPAddress.Parse("192.168.7.20"), ranges)).IsNull();
        await Assert.That(HostAddresses.Locate(Loopback)).IsEqualTo(Loopback);
    }

    /// <summary>A search finds the node, what it is called and how to know it again, but only looks for a lost one where it was before.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NodesAreFound()
    {
        await using var node = new TestNode(Studio);
        var network = CreateNetwork();
        var found = await network.ListAsync(node.Endpoint.Port, CancellationToken.None);
        var neighbor = Array.Find(found, static item => item.Address == Loopback)!;
        await Assert.That(neighbor.Name).IsEqualTo(Studio);
        await Assert.That(neighbor.TakesShortCodes).IsTrue();
        await Assert.That(neighbor.Fingerprint).IsEqualTo(node.Endpoint.Fingerprint);

        await Assert.That(await network.FindAsync(node.Endpoint with { Hosts = ["127.0.0.2"] }, CancellationToken.None)).IsEqualTo(Loopback);
        await Assert.That(await network.FindAsync(node.Endpoint with { Hosts = [HomeAddress] }, CancellationToken.None)).IsEmpty();
        await Assert.That(await network.FindAsync(node.Endpoint with { Hosts = ["127.0.0.2"], Fingerprint = "00" }, CancellationToken.None)).IsEmpty();
    }

    /// <summary>A node of an older version is found too, but it cannot be paired with a short code.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OlderNodesAreFound()
    {
        await using var node = new OlderNode();
        var found = await CreateNetwork().ListAsync(node.Endpoint.Port, CancellationToken.None);
        await Assert.That(found).HasSingleItem();
        await Assert.That(found[0].Fingerprint).IsEqualTo(node.Endpoint.Fingerprint);
        await Assert.That(found[0].TakesShortCodes).IsFalse();
    }

    /// <summary>A short code pairs a node once. A wrong code does not, and neither does a node that cannot prove that it knows it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ShortCodePairsOnce()
    {
        await using var node = new TestNode(Studio);
        var ticket = PairingTicket.Create(node.Endpoint.Hosts, node.Endpoint.Port, node.Endpoint.Fingerprint);
        NodeAuthority.Offer(node.Store, TimeProvider.System, ticket);
        var neighbor = new Neighbor(Loopback, node.Endpoint.Port, node.Endpoint.Fingerprint, Studio, string.Empty);
        await Assert.That(async () => await NodeConnector.PairAsync(neighbor, "2222-2222", CancellationToken.None)).Throws<AuthenticationException>();

        var acceptance = await NodeConnector.PairAsync(neighbor, ticket.ShortCode, CancellationToken.None);
        await using var master = new TestMaster(node.Endpoint with { Token = acceptance.Token });
        await master.ReadyAsync();
        await Assert.That(async () => await NodeConnector.PairAsync(neighbor, ticket.ShortCode, CancellationToken.None)).Throws<AuthenticationException>();

        await using var older = new OlderNode();
        var stranger = new Neighbor(Loopback, older.Endpoint.Port, older.Endpoint.Fingerprint, Studio, string.Empty);
        await Assert.That(async () => await NodeConnector.PairAsync(stranger, ticket.ShortCode, CancellationToken.None)).Throws<AuthenticationException>();
    }

    /// <summary>A master finds a node again that has another address now.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MasterFollowsANode()
    {
        await using var node = new TestNode();
        var search = new FakeSearch();
        search.Neighbors.Add(new(Loopback, node.Endpoint.Port, node.Endpoint.Fingerprint, "Host", string.Empty));
        await using var master = new TestMaster(node.Endpoint with { Hosts = [Former] }, search);
        await master.ReadyAsync();
        await Assert.That(master.Link.Host).IsEqualTo(Loopback);
        await Assert.That(search.Searches).IsEqualTo(1);
    }

    /// <summary>A master installs Tailscale on another computer and signs it in, but only when the owner lets masters do so.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MastersSetUpTailscale()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        store.SaveSettings(new() { Name = "Host", AllowsInstalls = false });
        using (var refusing = new TailnetService(new FakeTailnet(), new(store)))
        {
            await Assert.That((await refusing.AnswerAsync(TailnetWish.Read, CancellationToken.None)).State).IsEqualTo(TailnetState.Missing);
            await Assert.That(async () => await refusing.AnswerAsync(TailnetWish.Install, CancellationToken.None)).Throws<InvalidOperationException>();
        }

        store.SaveSettings(new() { Name = "Host", AllowsInstalls = true });
        var signIn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var service = new TailnetService(new FakeTailnet { SignIn = signIn.Task }, new(store));
        await Assert.That((await service.AnswerAsync(TailnetWish.Install, CancellationToken.None)).State).IsEqualTo(TailnetState.Disconnected);
        var pending = await service.AnswerAsync(TailnetWish.Connect, CancellationToken.None);
        await Assert.That(pending.IsWaiting).IsTrue();
        await Assert.That(pending.Link).IsEqualTo(FakeTailnet.Link.ToString());

        // Connect returns when the sign-in page is ready. Read the final state after the user completes it.
        signIn.SetResult();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        const int PollMilliseconds = 10;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(PollMilliseconds));
        while ((await service.AnswerAsync(TailnetWish.Read, deadline.Token)).IsWaiting)
        {
            _ = await timer.WaitForNextTickAsync(deadline.Token);
        }

        var report = await service.AnswerAsync(TailnetWish.Read, deadline.Token);
        await Assert.That(report.State).IsEqualTo(TailnetState.Connected);
        await Assert.That(report.Address).IsEqualTo(FakeTailnet.Address);
        await Assert.That(report.Problem).IsEmpty();
    }

    /// <summary>The wished address is tried first. The others stay known.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PreferredAddressComesFirst()
    {
        var saved = new SavedHost(Guid.NewGuid(), "Host", HomeAddress, 1, "AA", Secrets.CreateToken()) { LastAddress = NewAddress };
        await Assert.That(saved.ToEndpoint().Hosts[0]).IsEqualTo(NewAddress);
        var hosts = (saved with { Preferred = FakeTailnet.Address }).ToEndpoint().Hosts;
        await Assert.That(hosts[0]).IsEqualTo(FakeTailnet.Address);
        await Assert.That(hosts).Contains(NewAddress).And.Contains(HomeAddress);
    }

    /// <summary>The list shows new and known computers, asks for the code and adds the computer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NearbyComputersAreAdded()
    {
        var search = new FakeSearch();
        search.Neighbors.Add(new("192.168.1.3", 1, "CC", Studio, "win-x64"));
        search.Neighbors.Add(new("192.168.1.4", 1, "DD", "This one", "win-x64"));
        search.Neighbors.Add(new("192.168.1.5", 1, "EE", string.Empty, string.Empty));
        var asked = new List<string>();
        var nearby = new NearbyViewModel(search, static neighbor => neighbor.Fingerprint == "DD" ? null : string.Empty, (_, code) =>
        {
            asked.Add(code);
            return Task.FromResult(("Studio was added.", true));
        });
        await nearby.SearchAsync();
        await Assert.That(nearby.Items.Count).IsEqualTo(search.Neighbors.Count - 1);
        nearby.Choose(nearby.Items[0]);
        await Assert.That(nearby.HasChosen).IsFalse();
        await Assert.That(nearby.Message).Contains("older version");

        nearby.Choose(nearby.Items[1]);
        await Assert.That(nearby.Request).Contains(Studio);
        nearby.Code = "nothing";
        await nearby.PairAsync();
        await Assert.That(asked).IsEmpty();
        nearby.Code = "k7qp4m2x";
        await nearby.PairAsync();
        await Assert.That(asked).Contains("K7QP-4M2X").And.HasSingleItem();
        await Assert.That(nearby.Items[1].CanAdd).IsFalse();
        await Assert.That(nearby.HasChosen).IsFalse();
    }

    /// <summary>Creates a network that is only this computer.</summary>
    /// <returns>The network.</returns>
    private static LocalNetwork CreateNetwork() => new(static () => [LocalRange.Create(IPAddress.Loopback, SmallNetwork)!.Value], TimeProvider.System);
}
