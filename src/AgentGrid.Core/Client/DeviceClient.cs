// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Owns an exclusive, paired test-device connection.</summary>
/// <param name="channel">Pinned authenticated channel.</param>
internal sealed class DeviceClient(SecureChannel channel) : IDeviceConnection
{
    /// <summary>Serializes frame polling and user actions.</summary>
    private readonly SemaphoreSlim _requests = new(1, 1);

    /// <summary>Protects the request and disposal lifecycle.</summary>
    private readonly Lock _lifecycle = new();

    /// <summary>Completes when all registered callers leave.</summary>
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Shared disposal completion.</summary>
    private Task? _dispose;

    /// <summary>Registered running and queued callers.</summary>
    private int _active;

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        Task completion;
        lock (_lifecycle)
        {
            if (_active == 0)
            {
                _ = _drained.TrySetResult();
            }

            completion = _dispose ??= CloseAsync();
        }

        return new(completion);
    }

    /// <summary>Executes one fixed operation without interleaving frame polling.</summary>
    /// <param name="command">Frame, tap, swipe or orientation operation.</param>
    /// <param name="token">Operation lifetime.</param>
    /// <returns>A PNG for frame operations, otherwise an empty reply.</returns>
    /// <exception cref="ArgumentException">The command is invalid.</exception>
    /// <exception cref="InvalidDataException">The reply is invalid.</exception>
    public async Task<byte[]> ExecuteAsync(string command, CancellationToken token)
    {
        if (!DeviceFrame.Allows(command))
        {
            throw new ArgumentException("Unsupported test-device operation.", nameof(command));
        }

        Enter();
        try
        {
            await _requests.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await ExchangeAsync(command, token).ConfigureAwait(false);
            }
            finally
            {
                _ = _requests.Release();
            }
        }
        finally
        {
            Exit();
        }
    }

    /// <summary>Lists targets approved by the node owner.</summary>
    /// <param name="endpoint">Paired node.</param>
    /// <param name="token">Discovery lifetime.</param>
    /// <returns>Targets and an owner-facing notice.</returns>
    /// <exception cref="IOException">The node declines discovery.</exception>
    /// <exception cref="InvalidDataException">The inventory is malformed.</exception>
    internal static async Task<(DeviceTarget[] Targets, string Notice)> DiscoverAsync(NodeEndpoint endpoint, CancellationToken token)
    {
        await using var channel = await ConnectAsync(endpoint, string.Empty, token).ConfigureAwait(false);
        var reply = await Handshake.ReadAsync(channel.Stream, token).ConfigureAwait(false);
        if (reply.Kind != MessageKind.PreviewReady)
        {
            throw new IOException("The node declined test-device discovery.");
        }

        var reader = new WireReader(reply.Payload);
        var notice = reader.ReadString();
        var count = reader.ReadCount();
        const int maximumTargets = 256;
        if (count > maximumTargets)
        {
            throw new InvalidDataException("Too many test devices.");
        }

        var targets = new DeviceTarget[count];
        for (var index = 0; index < count; index++)
        {
            targets[index] = new(reader.ReadString(), reader.ReadString());
        }

        if (reader.HasMore)
        {
            throw new InvalidDataException("Unexpected test-device inventory data.");
        }

        return (targets, notice);
    }

    /// <summary>Reserves one target for this connection.</summary>
    /// <param name="endpoint">Paired node.</param>
    /// <param name="id">Opaque target identifier.</param>
    /// <param name="token">Setup lifetime.</param>
    /// <returns>The exclusive session.</returns>
    /// <exception cref="IOException">The device is unavailable.</exception>
    internal static async Task<DeviceClient> OpenAsync(NodeEndpoint endpoint, string id, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        var channel = await ConnectAsync(endpoint, id, token).ConfigureAwait(false);
        try
        {
            var reply = await Handshake.ReadAsync(channel.Stream, token).ConfigureAwait(false);
            if (reply.Kind != MessageKind.PreviewReady || reply.Payload.Length != 0)
            {
                throw new IOException("The test device is unavailable or already in use.");
            }

            return new(channel);
        }
        catch
        {
            await channel.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Authenticates before exposing a target identifier.</summary>
    /// <param name="endpoint">Paired node.</param>
    /// <param name="id">Target identifier or empty for inventory.</param>
    /// <param name="token">Setup lifetime.</param>
    /// <returns>The prepared connection.</returns>
    /// <exception cref="IOException">The peer refuses authentication.</exception>
    private static async Task<SecureChannel> ConnectAsync(NodeEndpoint endpoint, string id, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        const int setupSeconds = 10;
        deadline.CancelAfter(TimeSpan.FromSeconds(setupSeconds));
        var channel = await HostFinder.FindAsync(endpoint, deadline.Token).ConfigureAwait(false);
        try
        {
            var greeting = new Greeting(ProtocolLimits.Version, IsPairing: false, endpoint.Token, Environment.MachineName, Guid.Empty);
            await Handshake.SendAsync(channel.Stream, MessageKind.PreviewHello, greeting, WireCodec.WriteGreeting, deadline.Token).ConfigureAwait(false);
            if ((await Handshake.ReadAsync(channel.Stream, deadline.Token).ConfigureAwait(false)).Kind != MessageKind.Welcome)
            {
                throw new IOException("The node declined test-device access.");
            }

            await Handshake.SendAsync(channel.Stream, MessageKind.DeviceRequest, id, static (buffer, value) => buffer.WriteString(value), deadline.Token).ConfigureAwait(false);
            return channel;
        }
        catch
        {
            await channel.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Performs a serialized request and closes corrupted connections.</summary>
    /// <param name="command">Validated operation.</param>
    /// <param name="token">Operation lifetime.</param>
    /// <returns>The validated reply.</returns>
    /// <exception cref="InvalidDataException">The reply is invalid.</exception>
    private async Task<byte[]> ExchangeAsync(string command, CancellationToken token)
    {
        try
        {
            await McpPipeFrame.WriteAsync(channel.Stream, command, DeviceFrame.MaximumCommand, token).ConfigureAwait(false);
            var reply = await DeviceFrame.ReadAsync(channel.Stream, token).ConfigureAwait(false);
            if (command == "frame" ? !DeviceFrame.IsPng(reply) : reply.Length != 0)
            {
                throw new InvalidDataException("Invalid test-device reply.");
            }

            return reply;
        }
        catch
        {
            await channel.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Rejects new work once disposal starts.</summary>
    /// <exception cref="ObjectDisposedException">The session is closing.</exception>
    private void Enter()
    {
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_dispose is not null, this);
            _active++;
        }
    }

    /// <summary>Releases a registered caller after its semaphore use ends.</summary>
    private void Exit()
    {
        lock (_lifecycle)
        {
            _active--;
            if (_active == 0 && _dispose is not null)
            {
                _ = _drained.TrySetResult();
            }
        }
    }

    /// <summary>Closes transport before waiting for callers and releasing their gate.</summary>
    /// <returns>Disposal completion.</returns>
    private async Task CloseAsync()
    {
        try
        {
            await channel.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            await _drained.Task.ConfigureAwait(false);
            _requests.Dispose();
        }
    }
}
