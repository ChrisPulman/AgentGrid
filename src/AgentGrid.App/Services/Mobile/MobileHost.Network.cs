// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using AgentGrid.Core.Mobile;
using AgentGrid.Core.Security;
using Avalonia.Threading;

namespace AgentGrid.App.Services.Mobile;

/// <summary>Handles bounded mobile requests over TLS.</summary>
internal sealed partial class MobileHost
{
    /// <summary>Maximum time for an exchange.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>Accepts up to the configured number of connections.</summary>
    /// <param name="listener">Private socket.</param>
    /// <param name="certificate">Pinned identity.</param>
    /// <param name="token">Shutdown signal.</param>
    /// <returns>Completion of all connections.</returns>
    private async Task ServeAsync(TcpListener listener, X509Certificate2 certificate, CancellationToken token)
    {
        using (listener)
        using (certificate)
        {
            await RunWorkersAsync(listener, certificate, token).ConfigureAwait(false);
        }
    }

    /// <summary>Limits the number of concurrent exchanges.</summary>
    /// <param name="listener">Private socket.</param>
    /// <param name="certificate">Pinned identity.</param>
    /// <param name="token">Shutdown signal.</param>
    /// <returns>Completion of the pool.</returns>
    private Task RunWorkersAsync(TcpListener listener, X509Certificate2 certificate, CancellationToken token)
    {
        var workers = new Task[Capacity];
        for (var index = 0; index < workers.Length; index++)
        {
            workers[index] = AcceptAsync(listener, certificate, token);
        }

        return Task.WhenAll(workers);
    }

    /// <summary>Accepts one connection at a time per worker.</summary>
    /// <param name="listener">Private socket.</param>
    /// <param name="certificate">Pinned identity.</param>
    /// <param name="token">Shutdown signal.</param>
    /// <returns>Completion of this worker.</returns>
    private async Task AcceptAsync(TcpListener listener, X509Certificate2 certificate, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(token).ConfigureAwait(false);
                await ExchangeAsync(client, certificate, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Stop accepting before releasing the shared certificate.
        }
    }

    /// <summary>Receives one frame and sends one reply.</summary>
    /// <param name="client">Untrusted connection.</param>
    /// <param name="certificate">Pinned identity.</param>
    /// <param name="token">Shutdown signal.</param>
    /// <returns>Completion of the exchange.</returns>
    private async Task ExchangeAsync(TcpClient client, X509Certificate2 certificate, CancellationToken token)
    {
        using var connection = client;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(Timeout);
        try
        {
            await using var stream = new SslStream(connection.GetStream());
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, timeout.Token).ConfigureAwait(false);
            var message = await MobileFrames.ReadAsync(stream, MobileJson.Default.MobileEnvelope, MobileFrames.RequestLimit, timeout.Token).ConfigureAwait(false);
            var reply = await RouteAsync(message, timeout.Token).ConfigureAwait(false);
            await MobileFrames.WriteAsync(stream, reply, MobileJson.Default.MobileReply, MobileFrames.ReplyLimit, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or SocketException or AuthenticationException or OperationCanceledException or JsonException or InvalidDataException)
        {
            // Drop incomplete or invalid frames without returning protocol details.
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            AlertStatus = "A mobile request failed. Check the private profile and retry.";
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Authenticates before dispatch and checks for intervening revocation.</summary>
    /// <param name="message">Untrusted request.</param>
    /// <param name="token">Request deadline.</param>
    /// <returns>Scoped reply.</returns>
    private async Task<MobileReply> RouteAsync(MobileEnvelope message, CancellationToken token)
    {
        if (string.IsNullOrEmpty(message.Token) || message.Request is not { Text: not null, Path: not null, Answers: not null } request)
        {
            return new() { Error = "Invalid request." };
        }

        if (request.Action == "pair")
        {
            return Pair(request.Text, message.Token);
        }

        var hash = Secrets.Hash(message.Token);
        MobileDevice? device;
        lock (_gate)
        {
            device = Array.Find(_profile.Registrations, entry => Secrets.AreEqual(entry.Hash, hash))?.Device;
        }

        if (device is null)
        {
            return new() { Error = MobileTransport.Revoked };
        }

        var result = request.Action switch
        {
            "push" => RegisterPush(device, request),
            "queue" or "steer" => await QueueAsync(device, request, token).ConfigureAwait(false),
            _ => await DispatchAsync(device, request, token).ConfigureAwait(false),
        };
        return Authorized(device)
            ? result with { Grants = new(device.MayReview, device.MayAnswer, device.MayQueue, device.Alerts) }
            : new() { Error = MobileTransport.Revoked };
    }

    /// <summary>Checks for a current device grant.</summary>
    /// <param name="device">Authenticated phone.</param>
    /// <returns>Whether the grant remains active.</returns>
    private bool Authorized(MobileDevice device)
    {
        lock (_gate)
        {
            return Enabled && Array.Exists(_profile.Registrations, entry => entry.Device == device);
        }
    }

    /// <summary>Runs desktop operations on the UI thread.</summary>
    /// <param name="device">Authenticated phone.</param>
    /// <param name="request">Requested action.</param>
    /// <param name="token">Request deadline.</param>
    /// <returns>Result from the Master.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task<MobileReply> DispatchAsync(MobileDevice device, MobileRequest request, CancellationToken token) =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            return Authorized(device) ? await _handle(device, request, token) : new MobileReply { Error = MobileTransport.Revoked };
        }).WaitAsync(token);
}
