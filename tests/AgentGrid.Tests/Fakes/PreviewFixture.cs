// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AgentGrid.Tests.Fakes;

/// <summary>Owns an in-memory page served on a random loopback port.</summary>
internal sealed class PreviewFixture : IAsyncDisposable
{
    /// <summary>The bounded request buffer.</summary>
    private const int RequestBufferSize = 4096;

    /// <summary>The fixture socket.</summary>
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    /// <summary>The fixture lifetime.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The owned concurrent connections, including speculative browser sockets.</summary>
    private readonly List<Task> _requests = [];

    /// <summary>The owned server task.</summary>
    private readonly Task _server;

    /// <summary>Initializes a new instance of the <see cref="PreviewFixture"/> class.</summary>
    internal PreviewFixture()
    {
        _listener.Start();
        Address = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";
        _server = ServeAsync();
    }

    /// <summary>Gets the synthetic page URL.</summary>
    internal string Address { get; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _listener.Dispose();
        _stop.Dispose();
    }

    /// <summary>Stops serving so the browser can test unavailable-page recovery.</summary>
    /// <returns>The stopped server task.</returns>
    internal async Task StopAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _server;
        await Task.WhenAll(_requests);
    }

    /// <summary>Owns one connection so idle speculative sockets cannot block another browser.</summary>
    /// <param name="client">The accepted connection.</param>
    /// <param name="token">The fixture lifetime.</param>
    /// <returns>The connection lifetime.</returns>
    private static async Task RespondAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();
                var buffer = new byte[RequestBufferSize];
                if (await stream.ReadAsync(buffer, token) == 0)
                {
                    return;
                }

                const string Body = "<!doctype html><html><body><button>Fixture</button><input type=password value=secret></body></html>";
                var response = Encoding.UTF8.GetBytes(
                    $"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {Encoding.UTF8.GetByteCount(Body)}\r\nConnection: close\r\n\r\n{Body}");
                await stream.WriteAsync(response, token);
            }
            catch (OperationCanceledException)
            {
                // The fixture owns and ends idle connections.
            }
        }
    }

    /// <summary>Serves only the synthetic page.</summary>
    /// <returns>The server lifetime.</returns>
    private async Task ServeAsync()
    {
        var token = _stop.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                _requests.Add(RespondAsync(await _listener.AcceptTcpClientAsync(token), token));
            }
        }
        catch (OperationCanceledException)
        {
            // The test owns and ends the server.
        }
    }
}
