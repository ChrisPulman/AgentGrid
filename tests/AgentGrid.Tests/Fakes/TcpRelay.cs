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

    /// <summary>The work.</summary>
    private readonly Task _work;

    /// <summary>The number of the newest connection.</summary>
    private int _last;

    /// <summary>The connections up to this number lose everything without telling anyone.</summary>
    private volatile int _silent;

    /// <summary>The bytes that went through.</summary>
    private long _bytes;

    /// <summary>Whether the network is cut.</summary>
    private volatile bool _isCut;

    /// <summary>Initializes a new instance of the <see cref="TcpRelay"/> class.</summary>
    /// <param name="target">The port of the real host.</param>
    public TcpRelay(int target)
    {
        Target = target;
        _listener.Start();
        _work = Task.Run(AcceptAsync);
    }

    /// <summary>Gets the port of the relay.</summary>
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>Gets or sets the port of the real host.</summary>
    public int Target { get; set; }

    /// <summary>Gets the number of bytes that went through in both directions.</summary>
    public long Bytes => Interlocked.Read(ref _bytes);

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

    /// <summary>Loses everything on the open connections without closing them, as when a cable is pulled. New connections work.</summary>
    internal void Silence() => _silent = Volatile.Read(ref _last);

    /// <summary>Copies one direction of a connection.</summary>
    /// <param name="connection">The number of the connection.</param>
    /// <param name="source">The side that sends.</param>
    /// <param name="target">The side that receives.</param>
    /// <returns>A task that ends when the sender closes its side.</returns>
    private async Task CopyAsync(int connection, NetworkStream source, NetworkStream target)
    {
        var buffer = new byte[ushort.MaxValue];
        while (await source.ReadAsync(buffer, _stop.Token).ConfigureAwait(false) is > 0 and var size)
        {
            _ = Interlocked.Add(ref _bytes, size);
            if (connection > _silent)
            {
                await target.WriteAsync(buffer.AsMemory(0, size), _stop.Token).ConfigureAwait(false);
            }
        }
    }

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
            await target.ConnectAsync(IPAddress.Loopback, Target, _stop.Token).ConfigureAwait(false);
            _clients.Add(client);
            _clients.Add(target);
            var connection = Interlocked.Increment(ref _last);
            var up = CopyAsync(connection, client.GetStream(), target.GetStream());
            var down = CopyAsync(connection, target.GetStream(), client.GetStream());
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
