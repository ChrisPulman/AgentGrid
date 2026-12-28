// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies invocation across two independent authenticated Master links.</summary>
internal sealed class BotPairingTests
{
    /// <summary>Checks a remote owner's bot and the constrained local caller.</summary>
    /// <returns>The two live connections and assertions.</returns>
    [Test]
    internal async Task InvokesWithoutReadingHistory()
    {
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        var ticket = PairingTicket.Create(node.Endpoint.Hosts, node.Endpoint.Port, node.Endpoint.Fingerprint);
        NodeAuthority.Offer(node.Store, TimeProvider.System, ticket);
        var (acceptance, _) = await NodeConnector.PairAsync(ticket, CancellationToken.None);
        await using var owner = new TestMaster(node.Endpoint with { Token = acceptance.Token });
        await using var caller = new TestMaster(node.Endpoint);
        await owner.ReadyAsync();
        await caller.ReadyAsync();
        var token = CancellationToken.None;
        var list = new BotCommand(BotAction.List, Guid.Empty);
        var access = await HostCalls.BotsAsync(caller.Link, list, token);
        var agent = owner.Catalog[0];
        var host = node.Settings.Id;
        var profile = new NodeProfile(host, agent.Id, agent.Name, string.Empty, string.Empty, PermissionLevel.ReadOnly, string.Empty, string.Empty);
        var project = new ProjectInfo(Guid.NewGuid(), "Source", string.Empty, [new(host, repository.Root)]);
        var proposal = new BotDefinition(Guid.Empty, "Review", "Inspect only", "Read the project", project, profile, false, [access.Caller], null);
        var result = await HostCalls.BotsAsync(owner.Link, new(BotAction.Create, Guid.Empty) { Definition = proposal }, token);
        var id = result.Cards[0].Id;
        var started = await HostCalls.BotsAsync(caller.Link, new(BotAction.Run, id), token);
        await Assert.That(started.Cards[0].Definition).IsNull();
        await Assert.That(started.Cards[0].Runs).IsEmpty();
        await Wait.UntilAsync(() => !node.Driver.Requests.IsEmpty);
        var history = await HostCalls.BotsAsync(owner.Link, list, token);
        var run = history.Cards[0].Runs[0];
        await Assert.That(run.Caller).IsEqualTo(access.Caller);
        await Assert.That(node.Driver.Requests.ToArray()[0].WorkingDirectory).IsEqualTo(run.Workspace);
        var read = new ProjectCommand(ProjectAction.Read, run.Workspace);
        await Assert.That(() => HostCalls.RunProjectAsync(caller.Link, read, token)).Throws<InvalidOperationException>();
        var answer = await HostCalls.RunProjectAsync(owner.Link, read, token);
        await Assert.That(answer.State).IsNotNull();
        await using var reconnect = new TestMaster(node.Endpoint);
        await reconnect.ReadyAsync();
        await Wait.UntilAsync(() => reconnect.Observer.FirstList is not null);
        await Assert.That(reconnect.Observer.FirstList!).IsEmpty();
        var revoke = new BotCommand(BotAction.Revoke, id);
        await Assert.That(() => HostCalls.BotsAsync(caller.Link, revoke, token)).Throws<InvalidOperationException>();
        _ = await HostCalls.BotsAsync(owner.Link, revoke, token);
        var revoked = await HostCalls.BotsAsync(caller.Link, list, token);
        await Assert.That(revoked.Cards).IsEmpty();
    }
}
