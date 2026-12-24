// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Hosting;

namespace AgentGrid.Tests.Fakes;

/// <summary>Plays a host whose version speaks an older protocol, so that a master can only update it.</summary>
internal sealed class OlderNode : IAsyncDisposable
{
    /// <summary>The version of the host.</summary>
    internal const string Version = "0.0.1";

    /// <summary>The folder with its certificate.</summary>
    private readonly TestFolder _folder = new();

    /// <summary>Accepts the master.</summary>
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    /// <summary>The certificate.</summary>
    private readonly X509Certificate2 _certificate;

    /// <summary>Stops the host.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>The work.</summary>
    private readonly Task _work;

    /// <summary>Initializes a new instance of the <see cref="OlderNode"/> class.</summary>
    public OlderNode()
    {
        _certificate = NodeCertificate.Load(new(_folder.Path));
        _listener.Start();
        Endpoint = new([IPAddress.Loopback.ToString()], ((IPEndPoint)_listener.LocalEndpoint).Port, CertificatePin.GetFingerprint(_certificate), Secrets.CreateToken());
        _work = Task.Run(RunAsync);
    }

    /// <summary>Gets how to reach the host.</summary>
    public NodeEndpoint Endpoint { get; }

    /// <summary>Gets who the host is.</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Gets the messages that arrived.</summary>
    public ConcurrentQueue<MessageKind> Received { get; } = [];

    /// <summary>Gets the wishes that came with a version.</summary>
    public ConcurrentQueue<UpdateOffer> Offers { get; } = [];

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _listener.Dispose();
        _certificate.Dispose();
        _stop.Dispose();
        _folder.Dispose();
    }

    /// <summary>Accepts masters, one after the other.</summary>
    /// <returns>A task that ends with the host.</returns>
    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            using var client = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            await using var stream = new SslStream(client.GetStream());
            await stream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = _certificate }, _stop.Token).ConfigureAwait(false);
            _ = await Handshake.ReadAsync(stream, _stop.Token).ConfigureAwait(false);
            var identity = new NodeIdentity(Id, "Old host", RuntimeInformation.RuntimeIdentifier, Version, []);
            await Handshake.SendAsync(stream, MessageKind.Welcome, new Acceptance(identity, string.Empty, ProtocolLimits.Version - 1), WireCodec.WriteAcceptance, _stop.Token).ConfigureAwait(false);
            await ServeAsync(stream).ConfigureAwait(false);
        }
    }

    /// <summary>Answers a master.</summary>
    /// <param name="stream">The connection.</param>
    /// <returns>A task that ends with the connection.</returns>
    private async Task ServeAsync(SslStream stream)
    {
        using var sender = new FrameSender(stream);
        using var reader = new FrameReader(stream);
        var sending = sender.RunAsync(_stop.Token);

        // The form of this message has changed since, so the master must not read it.
        sender.Send(MessageKind.Status, 0, static (buffer, _) => buffer.WriteRaw([1]));
        while (await reader.ReadAsync(_stop.Token).ConfigureAwait(false))
        {
            Received.Enqueue(reader.Kind);
            if (reader.Kind == MessageKind.Call)
            {
                Answer(sender, reader.Payload);
            }
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Answers the offer of a version.</summary>
    /// <param name="sender">Sends the answer.</param>
    /// <param name="payload">The call.</param>
    private void Answer(FrameSender sender, ReadOnlySpan<byte> payload)
    {
        var message = new WireReader(payload);
        var number = message.ReadVarint();
        _ = message.ReadNumber();
        Offers.Enqueue(WireCodec.ReadOffer(message.ReadRest()));
        var status = new UpdateStatus(UpdateState.Checking, TestPublisher.Newer, string.Empty, []);
        sender.Send(MessageKind.Update, status, WireCodec.WriteUpdate);
        sender.Send(MessageKind.Reply, (number, status), static (buffer, state) =>
        {
            buffer.WriteVarint(state.number);
            buffer.WriteString(string.Empty);
            WireCodec.WriteUpdate(buffer, state.status);
        });
    }
}
