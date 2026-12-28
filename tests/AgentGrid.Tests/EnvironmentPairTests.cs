// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Security.Authentication;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks durable CLI pairing against a real TLS host.</summary>
internal sealed class EnvironmentPairTests
{
    /// <summary>Test value for EnvironmentKind.</summary>
    private const string EnvironmentKind = "environment";

    /// <summary>Test value for NameOption.</summary>
    private const string NameOption = "--name";

    /// <summary>Test value for Office.</summary>
    private const string Office = "office";

    /// <summary>Test value for RelayOption.</summary>
    private const string RelayOption = "--relay-port";

    /// <summary>Test value for InvalidTicket.</summary>
    private const string InvalidTicket = "not a ticket";

    /// <summary>Pairs through an explicit local forward, reconnects, and forgets only its own file.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task PairReconnectAndForget()
    {
        using var home = new TestFolder();
        await using var node = new TestNode();
        var ticket = PairingTicket.Create(["unreachable.invalid"], node.Endpoint.Port, node.Endpoint.Fingerprint);
        NodeAuthority.Offer(node.Store, TimeProvider.System, ticket);
        const string remaining = "following stdin stays unread";
        using var input = new StringReader($"{ticket}\n{remaining}");
        await using var output = new StringWriter();
        await TaskProfiles.RunAsync([EnvironmentKind, "pair", NameOption, Office, RelayOption, node.Relay.Port.ToString(CultureInfo.InvariantCulture)], output, home.Path, input);
        await Assert.That(await input.ReadToEndAsync()).IsEqualTo(remaining);
        var path = TaskProfiles.EndpointPath(Office, home.Path);
        var endpoint = await TaskCommand.ReadEndpointAsync(path);
        await Assert.That(endpoint.RelayPort).IsEqualTo(node.Relay.Port);
        await Assert.That(endpoint.Fingerprint).IsEqualTo(ticket.Fingerprint);
        await Assert.That(endpoint.Token).IsNotEmpty();
        await Assert.That(new TaskProfilesStore(home.Path).Load().Environments[0].DeviceId).IsEqualTo(Secrets.DeviceId(Secrets.Hash(endpoint.Token)));
        await Assert.That(output.ToString()).DoesNotContain(endpoint.Token);
        await Assert.That(output.ToString()).DoesNotContain(ticket.Code);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(home.Path, "profiles.json"))).DoesNotContain(endpoint.Token);
        await using (var link = await NodeConnector.ConnectAsync(endpoint, Guid.Empty, CancellationToken.None))
        {
            await Assert.That(link.Acceptance.Node.Id).IsEqualTo(node.Settings.Id);
        }

        await Assert.That(async () => await NodeConnector.PairAsync(ticket, node.Relay.Port, CancellationToken.None)).Throws<AuthenticationException>();
        await TaskProfiles.RunAsync([EnvironmentKind, "select", NameOption, Office], output, home.Path);
        await TaskProfiles.RunAsync([EnvironmentKind, "forget", NameOption, Office], output, home.Path);
        await Assert.That(File.Exists(path)).IsFalse();
        await Assert.That(new TaskProfilesStore(home.Path).Load().Environment).IsEmpty();
        await Assert.That(new TaskProfilesStore(home.Path).Load().Environments).IsEmpty();
        await using var independent = await NodeConnector.ConnectAsync(node.Endpoint, Guid.Empty, CancellationToken.None);
        await Assert.That(independent.Acceptance.Node.Id).IsEqualTo(node.Settings.Id);
    }

    /// <summary>Duplicate names preserve the ticket and externally managed files survive forgetting.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task DuplicateDoesNotConsumeTicket()
    {
        using var home = new TestFolder();
        await using var node = new TestNode();
        var external = Path.Combine(home.Path, "external.json");
        const string content = "external credentials remain unchanged";
        await File.WriteAllTextAsync(external, content);
        await using var output = new StringWriter();
        await TaskProfiles.RunAsync([EnvironmentKind, "set", NameOption, Office, "--config", external], output, home.Path);
        var ticket = PairingTicket.Create(node.Endpoint.Hosts, node.Endpoint.Port, node.Endpoint.Fingerprint);
        NodeAuthority.Offer(node.Store, TimeProvider.System, ticket);
        using var input = new StringReader(ticket.ToString());
        await Assert.That(async () => await TaskProfiles.RunAsync([EnvironmentKind, "pair", NameOption, Office], output, home.Path, input)).Throws<ArgumentException>();
        await Assert.That(await input.ReadToEndAsync()).IsEqualTo(ticket.ToString());
        var (acceptance, _) = await NodeConnector.PairAsync(ticket, CancellationToken.None);
        await Assert.That(acceptance.Token).IsNotEmpty();
        await TaskProfiles.RunAsync([EnvironmentKind, "forget", NameOption, Office], output, home.Path);
        await Assert.That(await File.ReadAllTextAsync(external)).IsEqualTo(content);
    }

    /// <summary>Malformed options and tickets never create environment credentials.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task InvalidPairingInput()
    {
        using var home = new TestFolder();
        await using var output = new StringWriter();
        using var input = new StringReader(InvalidTicket);
        string[][] commands =
        [
            [EnvironmentKind, "pair", NameOption, "../escape"],
            [EnvironmentKind, "pair", NameOption, Office, RelayOption, "0"],
            [EnvironmentKind, "pair", NameOption, Office, RelayOption, "65536"],
            [EnvironmentKind, "pair", NameOption, Office, "--config", "secret"],
            ["project", "pair", NameOption, Office],
        ];
        foreach (var command in commands)
        {
            await Assert.That(async () => await TaskProfiles.RunAsync(command, output, home.Path, input)).Throws<ArgumentException>();
        }

        await Assert.That(await input.ReadToEndAsync()).IsEqualTo(InvalidTicket);
        using var invalid = new StringReader(InvalidTicket);
        await Assert.That(async () => await TaskProfiles.RunAsync([EnvironmentKind, "pair", NameOption, Office], output, home.Path, invalid)).Throws<ArgumentException>();
        await Assert.That(new TaskProfilesStore(home.Path).Load().Environments).IsEmpty();
        await Assert.That(output.ToString()).IsEmpty();
    }

    /// <summary>Malformed managed profile names cannot delete files outside credential storage.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ManagedDeletionIsConfined()
    {
        using var home = new TestFolder();
        var external = Path.Combine(home.Path, "external.json");
        const string content = "preserved credential";
        await File.WriteAllTextAsync(external, content);
        var store = new TaskProfilesStore(home.Path);
        var profile = new TaskEnvironmentProfile("../external", external) { Managed = true };
        await Assert.That(() => store.Forget(profile)).Throws<IOException>();
        await Assert.That(() => store.Forget(profile with { Name = "external" })).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(external)).IsEqualTo(content);
    }
}
