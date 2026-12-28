// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.Services.Remote;
using AgentGrid.Core.Security;

namespace AgentGrid.Tests;

/// <summary>Exercises forwarding and the authenticated bootstrap handshake.</summary>
internal sealed class RemoteLaunchTests
{
    /// <summary>The local listener.</summary>
    private const string Local = "127.0.0.1";

    /// <summary>Loopback port chosen by the Master.</summary>
    private const int Port = 45_001;

    /// <summary>SSH alias in the fixture.</summary>
    private const string Alias = "build-machine";

    /// <summary>Checks non-interactive recovery cannot silently accept a host key.</summary>
    /// <returns>The transport assertions.</returns>
    [Test]
    internal async Task StrictForward()
    {
        var host = Host();
        var start = RemoteLaunch.Build(host, false, false, 0);
        await Assert.That(start.ArgumentList).Contains("StrictHostKeyChecking=yes");
        await Assert.That(start.ArgumentList).Contains("BatchMode=yes");
        await Assert.That(start.ArgumentList).Contains("127.0.0.1:45001:127.0.0.1:45002");
        const int destination = 2;
        await Assert.That(start.ArgumentList[^destination]).IsEqualTo(Alias);
        await Assert.That(start.ArgumentList[^1]).Contains("resume");
        var saved = host with { Preferred = Alias, Addresses = [Alias], LastAddress = Alias };
        var endpoint = saved.ToEndpoint().With(["other-machine"]);
        await Assert.That(endpoint.Hosts.Length).IsEqualTo(1);
        await Assert.That(endpoint.Hosts[0]).IsEqualTo(Local);
    }

    /// <summary>Rejects unexpected identities and routes all pairing to the bound forward.</summary>
    /// <returns>The identity assertions.</returns>
    [Test]
    internal async Task PinnedHandshake()
    {
        var host = Host();
        var id = Guid.NewGuid();
        var ticket = PairingTicket.Create([Alias, "other-machine"], Port + 1, "fingerprint");
        var line = $"AGENTGRID-REMOTE-1 {id:N} {ticket}";
        var parsed = RemoteLaunch.Parse(host, line);
        await Assert.That(parsed.Id).IsEqualTo(id);
        await Assert.That(parsed.Ticket!.Port).IsEqualTo(Port);
        await Assert.That(parsed.Ticket.Hosts.Length).IsEqualTo(1);
        await Assert.That(parsed.Ticket.Host).IsEqualTo(Local);
        await Assert.That(() => RemoteLaunch.Parse(host with { Id = Guid.NewGuid() }, $"AGENTGRID-REMOTE-1 {id:N} -")).Throws<IOException>();
        await Assert.That(() => RemoteLaunch.Parse(host with { RemoteWsl = true }, line)).Throws<IOException>();
        await Assert.That(() => RemoteLaunch.Build(host with { RemoteName = "-F" }, true, false, 0)).Throws<IOException>();
    }

    /// <summary>Checks that WSL names remain one argument outside shell code and uploads are explicit.</summary>
    /// <returns>The launch checks.</returns>
    [Test]
    internal async Task Distribution()
    {
        var host = Host() with { RemoteWsl = true, RemoteName = "Linux Work", RemoteStaged = true };
        var start = RemoteLaunch.Build(host, true, true, 1);
        await Assert.That(start.FileName).IsEqualTo("wsl.exe");
        await Assert.That(start.ArgumentList[1]).IsEqualTo(host.RemoteName);
        await Assert.That(start.ArgumentList[^1]).DoesNotContain(host.RemoteName);
        await Assert.That(start.ArgumentList[^1]).Contains("head -c 1");
        await Assert.That(RemoteLaunch.Build(host, false, false, 0).ArgumentList[^1]).DoesNotContain("mkdir");
        await Assert.That(() => RemoteLaunch.Build(host, true, true, 0)).Throws<IOException>();
    }

    /// <summary>Creates a new SSH enrollment request.</summary>
    /// <returns>The isolated profile.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static SavedHost Host() => new(Guid.Empty, Alias, Local, Port, string.Empty, string.Empty) { RemoteProfile = Guid.NewGuid(), RemoteName = Alias };
}
