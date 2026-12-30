// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using AgentGrid.App.Services.Forwarding;
using AgentGrid.Core.Client;
using AgentGrid.Engine.Previews;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises real TLS node forwards, local collisions and scope teardown.</summary>
internal sealed class WorkspaceServicesTests
{
    /// <summary>Opens the same remote service through two hosts and revokes only one mapping.</summary>
    /// <returns>The authenticated forwarding checks.</returns>
    [Test]
    internal async Task IsolatedMappingsAndRevocation()
    {
        using var folder = new TestFolder();
        using var workspace = new TestFolder();
        await using var service = new EchoService();
        await using var first = new TestNode("First");
        await using var second = new TestNode("Second");
        var one = new WorkspaceTarget(first.Settings.Id, first.Settings.Name, workspace.Path);
        var two = new WorkspaceTarget(second.Settings.Id, second.Settings.Name, workspace.Path);
        WorkspaceTarget[] targets = [one, two];
        var endpoints = new Dictionary<Guid, NodeEndpoint> { [one.HostId] = first.Endpoint, [two.HostId] = second.Endpoint };
        await using var manager = new WorkspaceServices(folder.Path, () => targets, id => endpoints.GetValueOrDefault(id));
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var token = timeout.Token;
        PreviewGrants.Set(first.Folder, workspace.Path, string.Empty, service.Port, true);
        PreviewGrants.Set(second.Folder, workspace.Path, string.Empty, service.Port, true);
        await Assert.That(await manager.ListAsync(one, token)).Contains(service.Port);
        var (firstMapping, created) = await manager.OpenAsync(one, service.Port, 0, token);
        var (secondMapping, _) = await manager.OpenAsync(two, service.Port, 0, token);
        await Assert.That(firstMapping.LocalPort).IsNotEqualTo(secondMapping.LocalPort);
        await Assert.That(firstMapping.RemotePort).IsEqualTo(secondMapping.RemotePort);
        await Assert.That(created).IsTrue();
        var reused = await manager.OpenAsync(one, service.Port, 0, token);
        await Assert.That(reused.Created).IsFalse();
        await Assert.That(reused.Mapping).IsEqualTo(firstMapping);
        await Assert.That(PreviewStatus.Read(folder.Path).Length).IsEqualTo(targets.Length);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, firstMapping.LocalPort, token);
        await EchoAsync(client, token);
        PreviewGrants.Set(first.Folder, workspace.Path, string.Empty, service.Port, false);
        await Wait.UntilAsync(() => manager.Active.Length == 1);
        await Assert.That(manager.Active[0]).IsEqualTo(secondMapping);
        await Assert.That(await ClosedAsync(client, token)).IsTrue();
        using var remaining = new TcpClient();
        await remaining.ConnectAsync(IPAddress.Loopback, secondMapping.LocalPort, token);
        await EchoAsync(remaining, token);
        targets = [two with { ProjectId = Guid.NewGuid() }];
        manager.Refresh();
        await Wait.UntilAsync(() => manager.Active.Length == 0);
        await Assert.That(await ClosedAsync(remaining, token)).IsTrue();
        await Assert.That(PreviewStatus.Read(folder.Path)).IsEmpty();
    }

    /// <summary>Rejects a busy local port and refuses a removed workspace.</summary>
    /// <returns>The collision and scope checks.</returns>
    [Test]
    internal async Task CollisionAndTeardown()
    {
        using var folder = new TestFolder();
        using var workspace = new TestFolder();
        await using var service = new EchoService();
        await using var node = new TestNode();
        var target = new WorkspaceTarget(node.Settings.Id, node.Settings.Name, workspace.Path);
        WorkspaceTarget[] targets = [target];
        await using var manager = new WorkspaceServices(folder.Path, () => targets, _ => node.Endpoint);
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var token = timeout.Token;
        await Assert.That(() => manager.OpenAsync(target, service.Port, 0, token)).Throws<IOException>();
        PreviewGrants.Set(node.Folder, workspace.Path, string.Empty, service.Port, true);
        using var occupied = new TcpListener(IPAddress.Loopback, 0);
        occupied.Start();
        var busy = ((IPEndPoint)occupied.LocalEndpoint).Port;
        await Assert.That(() => manager.OpenAsync(target, service.Port, busy, token)).Throws<IOException>();
        await Assert.That(manager.Active).IsEmpty();
        var (mapping, _) = await manager.OpenAsync(target, service.Port, 0, token);
        await manager.CloseAsync(mapping);
        await Assert.That(manager.Active).IsEmpty();
        targets = [];
        manager.Refresh();
        await Assert.That(() => manager.ListAsync(target, token)).Throws<IOException>();
        await Assert.That(() => manager.OpenAsync(target, service.Port, 0, token)).Throws<IOException>();
        await manager.CloseAsync(mapping);
    }

    /// <summary>Tests a real byte flowing through the node's authenticated transport.</summary>
    /// <param name="client">Local preview connection.</param>
    /// <param name="token">Test deadline.</param>
    /// <returns>The echo assertions.</returns>
    private static async Task EchoAsync(TcpClient client, CancellationToken token)
    {
        const byte value = 42;
        byte[] buffer = [value];
        var stream = client.GetStream();
        await stream.WriteAsync(buffer, token);
        buffer[0] = 0;
        await stream.ReadExactlyAsync(buffer, token);
        await Assert.That(buffer[0]).IsEqualTo(value);
    }

    /// <summary>Confirms a pending browser stream ends when its grant is revoked.</summary>
    /// <param name="client">Previously open local client.</param>
    /// <param name="token">Test deadline.</param>
    /// <returns>Whether the connection closed.</returns>
    private static async Task<bool> ClosedAsync(TcpClient client, CancellationToken token)
    {
        try
        {
            var buffer = new byte[1];
            return await client.GetStream().ReadAsync(buffer, token) == 0;
        }
        catch (IOException)
        {
            return true;
        }
    }

    /// <summary>A loopback service supporting several simultaneous preview clients.</summary>
    private sealed class EchoService : IAsyncDisposable
    {
        /// <summary>Accepts test connections.</summary>
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        /// <summary>Owns fixture cancellation.</summary>
        private readonly CancellationTokenSource _stop = new();

        /// <summary>Current connection tasks.</summary>
        private readonly List<Task> _clients = [];

        /// <summary>Accept loop lifetime.</summary>
        private readonly Task _work;

        /// <summary>Initializes a new instance of the <see cref="EchoService"/> class.</summary>
        internal EchoService()
        {
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _work = AcceptAsync();
        }

        /// <summary>Gets the active IPv4 loopback port.</summary>
        internal int Port { get; }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            await _work;
            await Task.WhenAll(_clients);
            _listener.Dispose();
            _stop.Dispose();
        }

        /// <summary>Echoes each read until the test session ends.</summary>
        /// <param name="client">Owned socket.</param>
        /// <param name="token">Fixture cancellation.</param>
        /// <returns>The connection lifetime.</returns>
        private static async Task EchoClientAsync(TcpClient client, CancellationToken token)
        {
            using (client)
            {
                try
                {
                    var stream = client.GetStream();
                    var buffer = new byte[1];
                    int count;
                    while ((count = await stream.ReadAsync(buffer, token)) != 0)
                    {
                        await stream.WriteAsync(buffer.AsMemory(0, count), token);
                    }
                }
                catch (Exception error) when (error is IOException or OperationCanceledException)
                {
                    // The manager or the fixture ended this stream.
                }
            }
        }

        /// <summary>Runs the disposable test listener.</summary>
        /// <returns>The accept lifetime.</returns>
        private async Task AcceptAsync()
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    var client = await _listener.AcceptTcpClientAsync(_stop.Token);
                    _clients.Add(EchoClientAsync(client, _stop.Token));
                }
            }
            catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                // Fixture teardown.
            }
        }
    }
}
