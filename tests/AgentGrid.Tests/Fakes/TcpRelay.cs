// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace AgentGrid.Tests.Fakes;

/// <summary>Stands between two hosts, so that a test can cut the network.</summary>
internal sealed class TcpRelay : IAsyncDisposable
{
    /// <summary>Accepts connections.</summary>
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    /// <summary>The open connections.</summary>
    private readonly ConcurrentBag<TcpClient> _clients = [];

    /// <summary>Stops the relay.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The port of the real host.</summary>
    private readonly int _target;

    /// <summary>The work.</summary>
    private readonly Task _work;

    /// <summary>Whether the network is cut.</summary>
    private volatile bool _isCut;

    /// <summary>Initializes a new instance of the <see cref="TcpRelay"/> class.</summary>
    /// <param name="target">The port of the real host.</param>
    public TcpRelay(int target)
    {
        _target = target;
        _listener.Start();
        _work = Task.Run(AcceptAsync);
    }

    /// <summary>Gets the port of the relay.</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        Cut();
        _listener.Dispose();
        await _work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
    }

    /// <summary>Cuts every connection and refuses new ones.</summary>
    internal void Cut()
    {
        _isCut = true;
        while (_clients.TryTake(out var client))
        {
            client.Dispose();
        }
    }

    /// <summary>Lets connections through again.</summary>
    internal void Restore() => _isCut = false;

    /// <summary>Copies both directions of a connection until one side closes it.</summary>
    /// <param name="client">The caller.</param>
    /// <returns>A task that ends with the connection.</returns>
    private async Task ServeAsync(TcpClient client)
    {
        if (_isCut)
        {
            client.Close();
            return;
        }

        using var target = new TcpClient();
        try
        {
            await target.ConnectAsync(IPAddress.Loopback, _target, _stop.Token).ConfigureAwait(false);
            _clients.Add(client);
            _clients.Add(target);
            var up = client.GetStream().CopyToAsync(target.GetStream(), _stop.Token);
            var down = target.GetStream().CopyToAsync(client.GetStream(), _stop.Token);
            _ = await Task.WhenAny(up, down).ConfigureAwait(false);
            client.Close();
            target.Close();
            await Task.WhenAll(up, down).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or SocketException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            client.Close();
        }
    }

    /// <summary>Accepts connections until the relay stops.</summary>
    /// <returns>A task that ends with the relay.</returns>
    private async Task AcceptAsync()
    {
        while (true)
        {
            var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            _ = ServeAsync(client);
        }
    }
}
