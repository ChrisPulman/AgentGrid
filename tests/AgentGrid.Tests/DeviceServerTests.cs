// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.TestDevices;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises device isolation, fixed operations and session cleanup.</summary>
internal sealed class DeviceServerTests
{
    /// <summary>Authenticated test identity.</summary>
    private const string PairedIdentity = "paired";

    /// <summary>Client without an endpoint for local rejection checks.</summary>
    private static readonly HttpClient _unusedClient = new();

    /// <summary>Reads split length prefixes, full screenshots and empty acknowledgements on a single asynchronous stream.</summary>
    /// <returns>The frame round trips.</returns>
    [Test]
    internal async Task FragmentedDeviceReplies()
    {
        const int frameSize = 190_160;
        const int iterations = 8;
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var pipe = new Pipe();
        await using var input = pipe.Reader.AsStream();
        await using var output = pipe.Writer.AsStream();
        var payload = new byte[frameSize];
        payload[^1] = byte.MaxValue;
        await Task.WhenAll(ReceiveAsync(), SendAsync());

        async Task ReceiveAsync()
        {
            for (var index = 0; index < iterations; index++)
            {
                var received = await DeviceFrame.ReadAsync(input, deadline.Token);
                await Assert.That(received.AsSpan().SequenceEqual(payload)).IsTrue();
                await Assert.That(await DeviceFrame.ReadAsync(input, deadline.Token)).IsEmpty();
            }
        }

        async Task SendAsync()
        {
            var header = new byte[sizeof(int)];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
            for (var index = 0; index < iterations; index++)
            {
                foreach (var part in header)
                {
                    await output.WriteAsync(new byte[] { part }, deadline.Token);
                }

                await output.WriteAsync(payload, deadline.Token);
                await DeviceFrame.WriteAsync(output, [], deadline.Token);
            }
        }
    }

    /// <summary>Unpaired credentials cannot discover device details.</summary>
    /// <returns>The rejected handshake.</returns>
    [Test]
    internal async Task RejectsUnpairedDiscovery()
    {
        await using var node = new TestNode();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var endpoint = node.Endpoint with { Token = Secrets.CreateToken() };
        await Assert.That(() => DeviceClient.DiscoverAsync(endpoint, deadline.Token)).Throws<IOException>();
    }

    /// <summary>Approval is required before invoking the driver.</summary>
    /// <returns>The denied request.</returns>
    [Test]
    internal async Task DeniedDiscoveryNeverInvokesDriver()
    {
        var driver = new Driver();
        using var ending = new CancellationTokenSource(Wait.Patience);
        await using var stream = new MemoryStream();
        await DeviceServer.RunAsync("denied", PairedIdentity, Selector(string.Empty), stream, ending, new(driver, static () => false));
        await Assert.That(driver.Discoveries).IsEqualTo(0);
        await Assert.That(stream.Length).IsEqualTo(0L);
    }

    /// <summary>Only one client can hold a target and disconnect releases it.</summary>
    /// <returns>The competing reservations.</returns>
    [Test]
    internal async Task ExclusiveReservationReleasesOnDisconnect()
    {
        var node = Guid.NewGuid().ToString("N");
        var driver = new Driver();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var first = await Pair.OpenAsync(deadline.Token);
        var serving = ServeAsync(node, first.Server.GetStream(), driver, deadline.Token);
        await Assert.That((await Handshake.ReadAsync(first.Client.GetStream(), deadline.Token)).Kind).IsEqualTo(MessageKind.PreviewReady);
        await using var second = await Pair.OpenAsync(deadline.Token);
        using var secondEnding = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        await DeviceServer.RunAsync(node, "other-paired", Selector(node), second.Server.GetStream(), secondEnding, new(driver, static () => true));
        await Assert.That(driver.Opens).IsEqualTo(1);
        first.Client.Dispose();
        await serving;
        await Assert.That(driver.Disposed).IsEqualTo(1);
        await using var third = await Pair.OpenAsync(deadline.Token);
        var reopened = ServeAsync(node, third.Server.GetStream(), driver, deadline.Token);
        await Assert.That((await Handshake.ReadAsync(third.Client.GetStream(), deadline.Token)).Kind).IsEqualTo(MessageKind.PreviewReady);
        third.Client.Dispose();
        await reopened;
        const int expectedOpens = 2;
        await Assert.That(driver.Opens).IsEqualTo(expectedOpens);
    }

    /// <summary>Disconnect during a cold start cancels setup and releases the exclusive target.</summary>
    /// <returns>The cancelled setup and subsequent reservation.</returns>
    [Test]
    internal async Task DisconnectDuringStartupReleasesTarget()
    {
        var node = Guid.NewGuid().ToString("N");
        var driver = new Driver { Startup = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var pair = await Pair.OpenAsync(deadline.Token);
        var serving = ServeAsync(node, pair.Server.GetStream(), driver, deadline.Token);
        await Assert.That(driver.Opens).IsEqualTo(1);
        pair.Client.Dispose();
        await Assert.That(() => serving.WaitAsync(deadline.Token)).Throws<OperationCanceledException>();
        await Assert.That(deadline.IsCancellationRequested).IsFalse();
        using var reservation = DeviceReservation.TryAcquire(node);
        await Assert.That(reservation).IsNotNull();
    }

    /// <summary>Setup remains bounded even when the ready session would allow a longer idle period.</summary>
    /// <returns>The startup cancellation check.</returns>
    [Test]
    internal async Task StartupDeadlineCancelsPendingOpen()
    {
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var pair = await Pair.OpenAsync(deadline.Token);
        var driver = new Driver { Startup = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        const int startupMilliseconds = 100;
        var options = new DeviceServerOptions(driver, static () => true, StartupTimeout: TimeSpan.FromMilliseconds(startupMilliseconds));
        var serving = ServeIdleAsync(pair.Server.GetStream(), options, deadline.Token);
        await Assert.That(() => serving.WaitAsync(deadline.Token)).Throws<OperationCanceledException>();
        await Assert.That(deadline.IsCancellationRequested).IsFalse();
        await Assert.That(driver.Opens).IsEqualTo(1);
    }

    /// <summary>Revocation and idle expiry close a session without another request.</summary>
    /// <param name="revoke">Whether to revoke instead of waiting for the idle deadline.</param>
    /// <returns>The released session.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task ReleasesIdleSessions(bool revoke)
    {
        var driver = new Driver { Startup = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var pair = await Pair.OpenAsync(deadline.Token);
        var approved = true;
        const int idleMilliseconds = 100;
        const int idleSeconds = 120;
        var idle = revoke ? TimeSpan.FromSeconds(idleSeconds) : TimeSpan.FromMilliseconds(idleMilliseconds);
        var task = ServeIdleAsync(pair.Server.GetStream(), new(driver, () => Volatile.Read(ref approved), idle), deadline.Token);
        if (!revoke)
        {
            // A cold start may outlast the idle limit. Only a ready session can be idle.
            await Task.Delay(idle + idle, deadline.Token);
        }

        driver.FinishStartup();
        await Assert.That((await Handshake.ReadAsync(pair.Client.GetStream(), deadline.Token)).Kind).IsEqualTo(MessageKind.PreviewReady);
        if (revoke)
        {
            Volatile.Write(ref approved, false);
        }

        var canceled = false;
        try
        {
            await task;
        }
        catch (OperationCanceledException) when (!deadline.IsCancellationRequested)
        {
            canceled = true;
        }

        await Assert.That(canceled).IsTrue();
        await Assert.That(driver.Disposed).IsEqualTo(1);
    }

    /// <summary>Frame polling and fixed actions return bounded binary replies.</summary>
    /// <returns>The device exchange.</returns>
    [Test]
    internal async Task DeliversFramesAndActions()
    {
        var driver = new Driver();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var pair = await Pair.OpenAsync(deadline.Token);
        var serving = ServeAsync(Guid.NewGuid().ToString("N"), pair.Server.GetStream(), driver, deadline.Token);
        var client = pair.Client.GetStream();
        await Assert.That((await Handshake.ReadAsync(client, deadline.Token)).Kind).IsEqualTo(MessageKind.PreviewReady);
        await McpPipeFrame.WriteAsync(client, "frame", DeviceFrame.MaximumCommand, deadline.Token);
        await Assert.That(DeviceFrame.IsPng(await DeviceFrame.ReadAsync(client, deadline.Token))).IsTrue();
        await McpPipeFrame.WriteAsync(client, "tap 20 30", DeviceFrame.MaximumCommand, deadline.Token);
        await Assert.That((await DeviceFrame.ReadAsync(client, deadline.Token)).Length).IsEqualTo(0);
        foreach (var command in new[] { "back", "home", "recents", "hold 12 34" })
        {
            await McpPipeFrame.WriteAsync(client, command, DeviceFrame.MaximumCommand, deadline.Token);
            await Assert.That((await DeviceFrame.ReadAsync(client, deadline.Token)).Length).IsEqualTo(0);
        }

        pair.Client.Dispose();
        await serving;
        await Assert.That(driver.Disposed).IsEqualTo(1);
    }

    /// <summary>Oversized lengths are rejected before allocating the frame body.</summary>
    /// <returns>The framing rejection.</returns>
    [Test]
    internal async Task RejectsOversizedFrameBeforeReadingBody()
    {
        var header = new byte[sizeof(int)];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header, DeviceFrame.Maximum + 1);
        await using var stream = new MemoryStream(header);
        await Assert.That(() => DeviceFrame.ReadAsync(stream, CancellationToken.None)).Throws<InvalidDataException>();
    }

    /// <summary>Only the fixed command vocabulary reaches the driver.</summary>
    /// <param name="command">Operation under test.</param>
    /// <param name="allowed">Expected validation result.</param>
    /// <returns>The validation assertion.</returns>
    [Test]
    [Arguments("frame", true)]
    [Arguments("tap 20 30", true)]
    [Arguments("swipe 1 2 3 4", true)]
    [Arguments("portrait", true)]
    [Arguments("landscape", true)]
    [Arguments("back", true)]
    [Arguments("home", true)]
    [Arguments("recents", true)]
    [Arguments("hold 12 34", true)]
    [Arguments("hold 1 2 1000", false)]
    [Arguments("hold -1 2", false)]
    [Arguments("hold 1 2;reboot", false)]
    [Arguments("back;reboot", false)]
    [Arguments("home KEYCODE_POWER", false)]
    [Arguments("keyevent KEYCODE_POWER", false)]
    [Arguments("shell rm -rf /", false)]
    [Arguments("tap -1 2", false)]
    [Arguments("tap 1 2 extra", false)]
    [Arguments("tap 1 2;reboot", false)]
    internal async Task RestrictsCommandVocabulary(string command, bool allowed) => await Assert.That(DeviceFrame.Allows(command)).IsEqualTo(allowed);

    /// <summary>Android-only operations are rejected before iOS sends an Appium request.</summary>
    /// <param name="command">The Android operation.</param>
    /// <returns>The rejection assertion.</returns>
    [Test]
    [Arguments("back")]
    [Arguments("home")]
    [Arguments("recents")]
    [Arguments("hold 12 34")]
    internal async Task IosRejectsAndroidOperations(string command)
    {
        var session = new IosSession(_unusedClient, "selected");
        await Assert.That(async () => await session.ExecuteAsync(command, CancellationToken.None)).Throws<ArgumentException>();
    }

    /// <summary>Encodes the initial target selector.</summary>
    /// <param name="id">Opaque target identifier.</param>
    /// <returns>The setup payload.</returns>
    private static byte[] Selector(string id)
    {
        using var buffer = new FrameBuffer();
        buffer.WriteString(id);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Runs the idle deadline within the server lifetime.</summary>
    /// <param name="stream">Test stream.</param>
    /// <param name="options">Approval and deadline.</param>
    /// <param name="token">Test timeout.</param>
    /// <returns>The idle server.</returns>
    private static async Task ServeIdleAsync(Stream stream, DeviceServerOptions options, CancellationToken token)
    {
        await using var connection = stream;
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(token);
        var id = Guid.NewGuid().ToString("N");
        await DeviceServer.RunAsync(id, PairedIdentity, Selector(id), connection, ending, options);
    }

    /// <summary>Observes normal peer disconnection.</summary>
    /// <param name="node">Isolated node key.</param>
    /// <param name="stream">Server stream.</param>
    /// <param name="driver">Fake driver.</param>
    /// <param name="token">Session lifetime.</param>
    /// <returns>The ending session.</returns>
    private static async Task ServeAsync(string node, Stream stream, Driver driver, CancellationToken token)
    {
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            await DeviceServer.RunAsync(node, PairedIdentity, Selector(node), stream, ending, new(driver, static () => true));
        }
        catch (IOException)
        {
            // Disconnect is the expected release signal.
        }
    }

    /// <summary>Supplies fake device inventory and sessions.</summary>
    private sealed class Driver : IDeviceDriver
    {
        /// <summary>Gets a pending session for slow setup tests.</summary>
        internal TaskCompletionSource<IDeviceSession>? Startup { get; init; }

        /// <summary>Gets inventory calls.</summary>
        internal int Discoveries { get; private set; }

        /// <summary>Gets reservations opened.</summary>
        internal int Opens { get; private set; }

        /// <summary>Gets reservations disposed.</summary>
        internal int Disposed { get; private set; }

        /// <inheritdoc/>
        public Task<DeviceInventory> DiscoverAsync(CancellationToken token)
        {
            Discoveries++;
            return Task.FromResult(new DeviceInventory([new("target", "Test device")], "Ready"));
        }

        /// <inheritdoc/>
        public Task<IDeviceSession> OpenAsync(string id, CancellationToken token)
        {
            Opens++;
            return Startup?.Task.WaitAsync(token) ?? Task.FromResult<IDeviceSession>(new Session(this));
        }

        /// <summary>Completes a deliberately delayed device open.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void FinishStartup() => Startup!.SetResult(new Session(this));

        /// <summary>Tracks release of a fake device reservation.</summary>
        /// <param name="owner">Owning driver.</param>
        private sealed class Session(Driver owner) : IDeviceSession
        {
            /// <inheritdoc/>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public Task<byte[]> ExecuteAsync(string command, CancellationToken token) =>
                Task.FromResult(command == "frame" ? Convert.FromHexString("89504E470D0A1A0A") : Array.Empty<byte>());

            /// <inheritdoc/>
            public ValueTask DisposeAsync()
            {
                owner.Disposed++;
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>Owns a pair of real duplex test streams.</summary>
    /// <param name="client">Client socket.</param>
    /// <param name="server">Server socket.</param>
    private sealed class Pair(TcpClient client, TcpClient server) : IAsyncDisposable
    {
        /// <summary>Gets the client socket.</summary>
        internal TcpClient Client => client;

        /// <summary>Gets the server socket.</summary>
        internal TcpClient Server => server;

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            client.Dispose();
            server.Dispose();
            return ValueTask.CompletedTask;
        }

        /// <summary>Creates connected sockets on loopback.</summary>
        /// <param name="token">Test deadline.</param>
        /// <returns>The connected pair.</returns>
        internal static async Task<Pair> OpenAsync(CancellationToken token)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var client = new TcpClient(AddressFamily.InterNetwork);
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, token);
                return new(client, await listener.AcceptTcpClientAsync(token));
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }
    }
}
