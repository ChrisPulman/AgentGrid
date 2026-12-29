// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Serves exclusive owner-approved test-device sessions.</summary>
internal static class DeviceServer
{
    /// <summary>Default inactivity limit.</summary>
    private static readonly TimeSpan _idleTimeout = TimeSpan.FromSeconds(120);

    /// <summary>Allows for simulator discovery and a cold WebDriverAgent build.</summary>
    private static readonly TimeSpan _simulatorStartup = TimeSpan.FromMinutes(7);

    /// <summary>Discovers devices or reserves and serves one target.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Authenticated paired identity.</param>
    /// <param name="payload">Target selector.</param>
    /// <param name="stream">Authenticated stream.</param>
    /// <param name="ending">Connection lifetime.</param>
    /// <param name="options">Optional test dependencies.</param>
    /// <returns>The session lifetime.</returns>
    internal static async Task RunAsync(string node, string hash, byte[] payload, Stream stream, CancellationTokenSource ending, DeviceServerOptions? options = null)
    {
        var id = ReadTarget(payload, hash);
        if (id is null)
        {
            return;
        }

        var allows = options?.Allows ?? (() => DeviceGrants.Allows(node, hash));
        if (!allows())
        {
            return;
        }

        var driver = options?.Driver ?? new DeviceDriver();
        var requested = options?.IdleTimeout;
        var idle = requested ?? _idleTimeout;
        ending.CancelAfter(StartupTimeout(id, requested));
        var watch = WatchAsync(allows, ending);
        try
        {
            if (id.Length == 0)
            {
                await DiscoverAsync(stream, driver, allows, ending.Token).ConfigureAwait(false);
                return;
            }

            await ServeTargetAsync(id, stream, driver, allows, ending, idle).ConfigureAwait(false);
        }
        finally
        {
            await ending.CancelAsync().ConfigureAwait(false);
            await watch.ConfigureAwait(false);
        }
    }

    /// <summary>Allows simulator setup to finish before measuring inactivity.</summary>
    /// <param name="id">Selected target or empty for discovery.</param>
    /// <param name="timeout">Optional explicit session deadline.</param>
    /// <returns>The initial time budget.</returns>
    internal static TimeSpan StartupTimeout(string id, TimeSpan? timeout) =>
        timeout ?? (id.StartsWith("ios:", StringComparison.Ordinal) ? _simulatorStartup : _idleTimeout);

    /// <summary>Reads only a complete bounded target selector for an authenticated identity.</summary>
    /// <param name="payload">Request data.</param>
    /// <param name="hash">Master identity.</param>
    /// <returns>The selector, or null on rejection.</returns>
    private static string? ReadTarget(byte[] payload, string hash)
    {
        var reader = new WireReader(payload);
        var id = reader.ReadString();
        const int maximumId = 1024;
        return reader.HasMore || id.Length > maximumId || string.IsNullOrWhiteSpace(hash) ? null : id;
    }

    /// <summary>Reserves a target before opening its driver session.</summary>
    /// <param name="id">Opaque target identifier.</param>
    /// <param name="stream">Authenticated stream.</param>
    /// <param name="driver">Platform adapter.</param>
    /// <param name="allows">Owner approval check.</param>
    /// <param name="ending">Session lifetime.</param>
    /// <param name="idle">Inactivity limit.</param>
    /// <returns>The exclusive session lifetime.</returns>
    /// <exception cref="InvalidDataException">The command or driver reply is invalid.</exception>
    private static async Task ServeTargetAsync(string id, Stream stream, IDeviceDriver driver, Func<bool> allows, CancellationTokenSource ending, TimeSpan idle)
    {
        using var reservation = DeviceReservation.TryAcquire(id);
        if (reservation is null)
        {
            return;
        }

        var next = McpPipeFrame.ReadAsync(stream, DeviceFrame.MaximumCommand, ending.Token);
        try
        {
            // A cold simulator may take minutes to open. Keep this read for the first command on success.
            await using var session = await OpenWhileConnectedAsync(driver, id, next, ending).ConfigureAwait(false);
            if (ending.IsCancellationRequested || !allows())
            {
                return;
            }

            ending.CancelAfter(idle);
            await Handshake.SendAsync(stream, MessageKind.PreviewReady, 0, static (_, _) => { }, ending.Token).ConfigureAwait(false);
            while (true)
            {
                var command = await next.ConfigureAwait(false);
                if (!allows() || !DeviceFrame.Allows(command))
                {
                    throw new InvalidDataException("Test-device operation is not permitted.");
                }

                ending.CancelAfter(idle);
                next = McpPipeFrame.ReadAsync(stream, DeviceFrame.MaximumCommand, ending.Token);
                var operation = session.ExecuteAsync(command, ending.Token);
                await CompleteOperationAsync(operation, next, ending).ConfigureAwait(false);
                var reply = await operation.ConfigureAwait(false);
                if (!allows() || (command == "frame" ? !DeviceFrame.IsPng(reply) : reply.Length != 0))
                {
                    throw new InvalidDataException("Invalid test-device reply.");
                }

                await DeviceFrame.WriteAsync(stream, reply, ending.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            await ending.CancelAsync().ConfigureAwait(false);
            await ObserveAsync(next).ConfigureAwait(false);
        }
    }

    /// <summary>Cancels startup on disconnect or a premature command and returns any late session for disposal.</summary>
    /// <param name="driver">Selected adapter.</param>
    /// <param name="id">Reserved target.</param>
    /// <param name="next">First command or connection closure.</param>
    /// <param name="ending">Session lifetime.</param>
    /// <returns>The opened driver session.</returns>
    private static async Task<IDeviceSession> OpenWhileConnectedAsync(IDeviceDriver driver, string id, Task next, CancellationTokenSource ending)
    {
        var opening = driver.OpenAsync(id, ending.Token);
        if (await Task.WhenAny(next, opening).ConfigureAwait(false) == next)
        {
            await ending.CancelAsync().ConfigureAwait(false);
        }

        return await opening.ConfigureAwait(false);
    }

    /// <summary>Returns a bounded inventory after rechecking owner approval.</summary>
    /// <param name="stream">Authenticated stream.</param>
    /// <param name="driver">Platform adapter.</param>
    /// <param name="allows">Current approval check.</param>
    /// <param name="token">Session lifetime.</param>
    /// <returns>The inventory reply.</returns>
    private static async Task DiscoverAsync(Stream stream, IDeviceDriver driver, Func<bool> allows, CancellationToken token)
    {
        var inventory = await driver.DiscoverAsync(token).ConfigureAwait(false);
        const int maximumTargets = 256;
        const int maximumNotice = 4096;
        const int maximumName = 1024;
        if (inventory.Targets.Length > maximumTargets || inventory.Notice.Length > maximumNotice || !allows())
        {
            return;
        }

        foreach (var target in inventory.Targets)
        {
            if (string.IsNullOrWhiteSpace(target.Id) || target.Id.Length > maximumName || target.Name.Length > maximumName)
            {
                return;
            }
        }

        await Handshake.SendAsync(
            stream,
            MessageKind.PreviewReady,
            inventory,
            static (buffer, value) =>
            {
                buffer.WriteString(value.Notice);
                buffer.WriteCount(value.Targets.Length);
                foreach (var target in value.Targets)
                {
                    buffer.WriteString(target.Id);
                    buffer.WriteString(target.Name);
                }
            },
            token).ConfigureAwait(false);
    }

    /// <summary>Watches revocation even when the remote client is idle.</summary>
    /// <param name="allows">Current approval check.</param>
    /// <param name="ending">Shared lifetime.</param>
    /// <returns>The monitor lifetime.</returns>
    private static async Task WatchAsync(Func<bool> allows, CancellationTokenSource ending)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ending.Token).ConfigureAwait(false);
                if (allows())
                {
                    continue;
                }

                await ending.CancelAsync().ConfigureAwait(false);
                return;
            }
        }
        catch (OperationCanceledException) when (ending.IsCancellationRequested)
        {
            // Session completion also stops the revocation monitor.
        }
    }

    /// <summary>Cancels driver work when the peer disconnects or pipelines commands.</summary>
    /// <param name="operation">Pending driver action.</param>
    /// <param name="next">Concurrent disconnect watch.</param>
    /// <param name="ending">Session lifetime.</param>
    /// <returns>The completed operation.</returns>
    /// <exception cref="InvalidDataException">The peer pipelines commands.</exception>
    private static async Task CompleteOperationAsync(Task operation, Task next, CancellationTokenSource ending)
    {
        if (await Task.WhenAny(operation, next).ConfigureAwait(false) != next)
        {
            return;
        }

        await ending.CancelAsync().ConfigureAwait(false);
        await ObserveAsync(operation).ConfigureAwait(false);
        await next.ConfigureAwait(false);
        throw new InvalidDataException("Test-device operations must be serialized.");
    }

    /// <summary>Observes session-owned work after shutdown.</summary>
    /// <param name="task">Pending read or driver action.</param>
    /// <returns>Cleanup completion.</returns>
    private static async Task ObserveAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
            // These failures are expected when either endpoint closes the session.
        }
    }
}
