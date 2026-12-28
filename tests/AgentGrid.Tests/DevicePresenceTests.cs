// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises paired device inventory over real TLS connections.</summary>
internal sealed class DevicePresenceTests
{
    /// <summary>The disconnected inventory label.</summary>
    private const string Offline = "Offline";

    /// <summary>The maximum wait for a revocation poll.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(12);

    /// <summary>The interval between presence observations.</summary>
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(20);

    /// <summary>A device becomes offline when its last session closes and reconnects with the same identity.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task DisconnectAndReconnectFollowAuthenticatedSessions()
    {
        await using var node = new TestNode();
        var token = AddDevice(node, "Laptop");
        var hash = Secrets.Hash(token);
        await Assert.That(DevicePresence.Read(node.Folder, hash)).IsEqualTo(Offline);
        var link = await NodeConnector.ConnectAsync(node.Endpoint with { Token = token }, Guid.NewGuid(), CancellationToken.None);
        await ReachAsync(node, hash, true);
        await link.DisposeAsync();
        await ReachAsync(node, hash, false);
        await using var reconnected = await NodeConnector.ConnectAsync(node.Endpoint with { Token = token }, Guid.NewGuid(), CancellationToken.None);
        await ReachAsync(node, hash, true);
        var snapshot = await File.ReadAllTextAsync(Path.Combine(node.Folder, DevicePresence.FileName));
        await Assert.That(snapshot.Contains(token, StringComparison.Ordinal)).IsFalse();
        await Assert.That(snapshot.Contains("Laptop", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Two devices and duplicate sessions are independent, and revocation removes every revoked session.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task ConcurrentDevicesAndRevocationRemainIndependent()
    {
        await using var node = new TestNode();
        var first = AddDevice(node, "First");
        var second = AddDevice(node, "Second");
        var firstHash = Secrets.Hash(first);
        var secondHash = Secrets.Hash(second);
        var link = await NodeConnector.ConnectAsync(node.Endpoint with { Token = first }, Guid.NewGuid(), CancellationToken.None);
        await using var duplicate = await NodeConnector.ConnectAsync(node.Endpoint with { Token = first }, Guid.NewGuid(), CancellationToken.None);
        await using var other = await NodeConnector.ConnectAsync(node.Endpoint with { Token = second }, Guid.NewGuid(), CancellationToken.None);
        await ReachAsync(node, firstHash, true);
        await ReachAsync(node, secondHash, true);
        await link.DisposeAsync();
        await ReachAsync(node, firstHash, true);
        var remaining = new List<TrustedMaster>();
        foreach (var master in node.Store.LoadMasters())
        {
            if (!Secrets.AreEqual(master.TokenHash, firstHash))
            {
                remaining.Add(master);
            }
        }

        node.Store.SaveMasters([.. remaining]);
        await ReachAsync(node, firstHash, false);
        await ReachAsync(node, secondHash, true);
    }

    /// <summary>Local owner and provider sessions produce no paired device inventory.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task LocalOwnerDoesNotPublishDevicePresence()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        await Assert.That(DevicePresence.Read(node.Folder, Secrets.Hash(node.Endpoint.Token))).IsEqualTo(Offline);
        await Assert.That(File.Exists(Path.Combine(node.Folder, DevicePresence.FileName))).IsFalse();
    }

    /// <summary>Creates a paired credential in the owner-managed inventory.</summary>
    /// <param name="node">The TLS host.</param>
    /// <param name="name">The device name.</param>
    /// <returns>The credential.</returns>
    private static string AddDevice(TestNode node, string name)
    {
        var token = Secrets.CreateToken();
        node.Store.SaveMasters([.. node.Store.LoadMasters(), new(name, Secrets.Hash(token), TimeProvider.System.GetUtcNow())]);
        return token;
    }

    /// <summary>Waits for asynchronous authentication, disconnection, or the host's revocation poll.</summary>
    /// <param name="node">The host.</param>
    /// <param name="hash">The device identity.</param>
    /// <param name="connected">The expected state.</param>
    /// <returns>The assertion task.</returns>
    private static async Task ReachAsync(TestNode node, string hash, bool connected)
    {
        var started = Stopwatch.GetTimestamp();
        var expected = connected ? "Connected · Loopback TCP + TLS" : Offline;
        while (DevicePresence.Read(node.Folder, hash) != expected && Stopwatch.GetElapsedTime(started) < Timeout)
        {
            await Task.Delay(Poll);
        }

        await Assert.That(DevicePresence.Read(node.Folder, hash)).IsEqualTo(expected);
    }
}
