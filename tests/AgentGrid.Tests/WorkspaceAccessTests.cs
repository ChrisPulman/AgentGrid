// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises paired workspace access independently of a running desktop.</summary>
internal sealed class WorkspaceAccessTests
{
    /// <summary>Ambiguous names never revoke another device.</summary>
    /// <returns>Checks the node owner's CLI and credential matching.</returns>
    [Test]
    internal async Task DeviceSelectors()
    {
        await using var node = new TestNode();
        using var profile = new TestFolder();
        using var other = new TestFolder();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var first = await PairAsync(profile.Path, node, deadline.Token);
        var second = await PairAsync(other.Path, node, deadline.Token);
        var id = Secrets.DeviceId(Secrets.Hash(first.Token));
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        await Assert.That(await DeviceCommand.ListAsync(node.Folder, output)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains(id);
        await Assert.That(output.ToString()).DoesNotContain(first.Token);
        await Assert.That(await DeviceCommand.RevokeAsync(node.Folder, [Environment.MachineName], output)).IsEqualTo(1);
        await Assert.That(await DeviceCommand.RevokeAsync(node.Folder, ["--device", id], output)).IsEqualTo(0);
        await Assert.That(node.Store.LoadMasters()).HasSingleItem();
        await Assert.That(node.Store.LoadMasters()[0].TokenHash).IsEqualTo(Secrets.Hash(second.Token));
        await Assert.That(new TaskProfilesStore(profile.Path).Load().Environments[0].DeviceId).IsEqualTo(id);
    }

    /// <summary>Two named environments stay isolated while a disconnected task completes on its node.</summary>
    /// <returns>The live node assertions.</returns>
    [Test]
    internal async Task ReconnectAfterDesktopExit()
    {
        using var profile = new TestFolder();
        await using var first = new TestNode("East");
        await using var second = new TestNode("West");
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var token = timeout.Token;
        const string projectName = "EastProject";
        var east = await PairAsync(profile.Path, first, token);
        var west = await PairAsync(profile.Path, second, token);
        await using var output = new StringWriter(CultureInfo.InvariantCulture);
        _ = Directory.CreateDirectory(Path.Combine(first.Folder, projectName));
        await Assert.That(await WorkspaceCatalog.RunAsync(east, ["--directory", first.Folder], output, token)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains(projectName);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await WorkspaceCatalog.RunAsync(west, ["--directory", second.Folder], output, token)).IsEqualTo(0);
        await Assert.That(output.ToString()).DoesNotContain(projectName);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Driver.BeforeWrite = () => release.Task;
        TaskOptions options;
        await using (var desktop = new TestMaster(first.Endpoint))
        {
            await desktop.ReadyAsync();
            options = new(TaskOptions.Submit, Guid.NewGuid(), desktop.Catalog[0].Id, first.Folder, PermissionLevel.Supervised);
            const string prompt = $"{FakeDriver.WriteMark}result.txt durable";
            await Assert.That(await TaskAutomation.RunAsync(east, options, prompt, output, token)).IsEqualTo(0);
            await Wait.UntilAsync(() => first.Driver.WasAskedToWrite);
        }

        release.SetResult();
        var reloaded = await TaskCommand.ReadEndpointAsync(TaskProfiles.EndpointPath(first.Settings.Name, profile.Path));
        _ = output.GetStringBuilder().Clear();
        var follow = options with { Action = "events" };
        await Assert.That(await TaskAutomation.RunAsync(reloaded, follow, string.Empty, output, token)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("written");
        await Assert.That(first.Driver.Requests.Count).IsEqualTo(1);
        await Assert.That(await TaskAutomation.RunAsync(west, follow, string.Empty, output, token)).IsEqualTo(TaskExit.Unknown);
        await Assert.That(second.Driver.Requests).IsEmpty();
    }

    /// <summary>Checks direct preference, pinned relay identity and restored direct access.</summary>
    /// <returns>Transport assertions.</returns>
    [Test]
    internal async Task DirectThenAuthenticatedRelay()
    {
        using var profile = new TestFolder();
        await using var node = new TestNode();
        await using var wrong = new TestNode();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var token = timeout.Token;
        var endpoint = await PairAsync(profile.Path, node, token);
        var direct = endpoint with { RelayPort = node.Relay.Port };
        await using (var link = await NodeConnector.ConnectAsync(direct, Guid.NewGuid(), token))
        {
            await Assert.That(link.Relayed).IsFalse();
            await Assert.That(node.Relay.Bytes).IsEqualTo(0L);
        }

        var fallback = direct with { Port = wrong.Endpoint.Port };
        await using (var link = await NodeConnector.ConnectAsync(fallback, Guid.NewGuid(), token))
        {
            await Assert.That(link.Relayed).IsTrue();
            await Assert.That(link.Acceptance.Node.Id).IsEqualTo(node.Settings.Id);
            var hash = Secrets.Hash(endpoint.Token);
            await Wait.UntilAsync(() => DevicePresence.Read(node.Folder, hash).Contains("Relay", StringComparison.Ordinal));
        }

        node.Relay.Target = wrong.Endpoint.Port;
        await Assert.That(() => NodeConnector.ConnectAsync(fallback, Guid.NewGuid(), token)).Throws<IOException>();
        await using var restored = await NodeConnector.ConnectAsync(direct, Guid.NewGuid(), token);
        await Assert.That(restored.Relayed).IsFalse();
    }

    /// <summary>Orders private routes first but respects an explicit override and isolated transports.</summary>
    /// <returns>Ordering assertions.</returns>
    [Test]
    internal async Task RoutePolicy()
    {
        string[] addresses = ["example.invalid", "192.168.1.8", "100.101.2.3", "fd00::1"];
        var ordered = DeviceRoutes.Order(addresses);
        await Assert.That(ordered[0]).IsEqualTo(addresses[1]);
        await Assert.That(ordered[^1]).IsEqualTo(addresses[0]);
        var host = new SavedHost(Guid.NewGuid(), "Remote", addresses[1], 1, "pin", Secrets.CreateToken()) { Preferred = addresses[0], RelayPort = 1 };
        await Assert.That(host.ToEndpoint().KeepOrder).IsTrue();
        await Assert.That(host.ToEndpoint().RelayPort).IsEqualTo(1);
        var isolated = host with { RemoteProfile = Guid.NewGuid() };
        await Assert.That(isolated.ToEndpoint().RelayPort).IsEqualTo(0);
    }

    /// <summary>Pairs one client with its own private environment.</summary>
    /// <param name="profile">Isolated client storage.</param>
    /// <param name="node">Independent environment.</param>
    /// <param name="token">Deadline.</param>
    /// <returns>Reloaded endpoint.</returns>
    private static async Task<NodeEndpoint> PairAsync(string profile, TestNode node, CancellationToken token)
    {
        var ticket = PairingTicket.Create(node.Endpoint.Hosts, node.Endpoint.Port, node.Endpoint.Fingerprint);
        NodeAuthority.Offer(node.Store, TimeProvider.System, ticket);
        using var input = new StringReader(ticket.ToString());
        _ = await TaskProfiles.RunAsync(["environment", "pair", "--name", node.Settings.Name], TextWriter.Null, profile, input, token);
        return await TaskCommand.ReadEndpointAsync(TaskProfiles.EndpointPath(node.Settings.Name, profile));
    }
}
