// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using AgentGrid.Core.Client;
using AgentGrid.Core.Wire;

namespace AgentGrid.Engine.Previews;

/// <summary>Serves a paired Master on a dedicated TLS stream.</summary>
internal static class PreviewSession
{
    /// <summary>Checks owner permissions before listing or accessing loopback.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Authenticated Master identity.</param>
    /// <param name="controlPort">Excluded node protocol listener.</param>
    /// <param name="stream">Secure stream.</param>
    /// <param name="ending">Connection lifetime.</param>
    /// <returns>The session lifetime.</returns>
    internal static async Task RunAsync(string node, string hash, int controlPort, Stream stream, CancellationTokenSource ending)
    {
        var request = await Handshake.ReadAsync(stream, ending.Token).ConfigureAwait(false);
        if (request.Kind == MessageKind.ReplyToolRequest && request.Payload.Length == 0)
        {
            await SharedTools.ReplyToolWire.RunAsync(node, hash, stream, ending).ConfigureAwait(false);
            return;
        }

        if (request.Kind == MessageKind.ManagedSettingsRequest && request.Payload.Length == 0)
        {
            await Managed.ManagedSettingsWire.RunAsync(node, hash, stream, ending).ConfigureAwait(false);
            return;
        }

        if (request.Kind == MessageKind.SharedToolRequest && request.Payload.Length == 0)
        {
            await SharedTools.SharedToolWire.RunAsync(node, hash, stream, ending).ConfigureAwait(false);
            return;
        }

        if (request.Kind == MessageKind.DeviceRequest)
        {
            await TestDevices.DeviceServer.RunAsync(node, hash, request.Payload, stream, ending).ConfigureAwait(false);
            return;
        }

        if (request.Kind == MessageKind.BrowserRequest)
        {
            await ServeBrowserAsync(node, hash, request.Payload, stream, ending).ConfigureAwait(false);
            return;
        }

        if (request.Kind != MessageKind.PreviewRequest)
        {
            return;
        }

        await ServePortAsync(node, hash, controlPort, stream, ending, request.Payload).ConfigureAwait(false);
    }

    /// <summary>Handles workspace listener operations after authentication.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Master identity.</param>
    /// <param name="controlPort">Excluded node listener.</param>
    /// <param name="stream">Authenticated connection.</param>
    /// <param name="ending">Connection lifetime.</param>
    /// <param name="payload">Port selection.</param>
    /// <returns>The operation lifetime.</returns>
    private static async Task ServePortAsync(string node, string hash, int controlPort, Stream stream, CancellationTokenSource ending, byte[] payload)
    {
        var token = ending.Token;
        var reader = new WireReader(payload);
        var folder = reader.ReadString();
        var port = reader.ReadNumber();
        if (reader.HasMore || port == controlPort || port > IPEndPoint.MaxPort)
        {
            return;
        }

        var ports = PreviewGrants.List(node, folder, hash);
        if (port == 0)
        {
            await ReplyAsync(stream, Array.FindAll(ports, value => value != controlPort), token).ConfigureAwait(false);
            return;
        }

        if (Array.IndexOf(ports, port) < 0)
        {
            return;
        }

        await ForwardAsync(node, hash, folder, port, stream, ending).ConfigureAwait(false);
    }

    /// <summary>Validates browser setup before reserving a node-local listener.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Authenticated owner.</param>
    /// <param name="payload">Browser setup frame.</param>
    /// <param name="stream">Authenticated Master stream.</param>
    /// <param name="ending">Connection lifetime.</param>
    /// <returns>The browser relay lifetime.</returns>
    private static async Task ServeBrowserAsync(string node, string hash, byte[] payload, Stream stream, CancellationTokenSource ending)
    {
        var setup = new WireReader(payload);
        var pipe = setup.ReadString();
        var secret = setup.ReadString();
        var task = setup.HasMore ? setup.ReadGuid() : Guid.Empty;
        var device = task != Guid.Empty ? new AgentGrid.Core.Contracts.TaskDevice(setup.ReadGuid(), setup.ReadString()) : null;
        if (setup.HasMore || !ValidPipe(pipe, secret))
        {
            return;
        }

        if (device is not null && !AllowsDevice(node, hash, device))
        {
            return;
        }

        using var registration = device is null ? null : TestDevices.TaskDeviceRelay.Register(node, hash, task, device, $"{pipe}.{secret}", ending.Token);
        const int minutes = 10;
        ending.CancelAfter(device is null ? Timeout.InfiniteTimeSpan : TimeSpan.FromMinutes(minutes));
        await BrowserRelay.ServeNodeAsync(stream, pipe, secret, ending.Token).ConfigureAwait(false);
    }

    /// <summary>Validates the local pipe capability shape.</summary>
    /// <param name="pipe">Random pipe identifier.</param>
    /// <param name="secret">Ephemeral credential.</param>
    /// <returns>Whether the capability is well formed.</returns>
    private static bool ValidPipe(string pipe, string secret) =>
        Guid.TryParseExact(pipe, "N", out _) && secret.Length <= McpPipeFrame.MaximumToken && !string.IsNullOrWhiteSpace(secret);

    /// <summary>Checks an exact device binding and current owner consent.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Authenticated owner.</param>
    /// <param name="device">Exact task selection.</param>
    /// <returns>Whether the task binding is authorized.</returns>
    private static bool AllowsDevice(string node, string hash, AgentGrid.Core.Contracts.TaskDevice device) =>
        device.HostId != Guid.Empty && !string.IsNullOrWhiteSpace(device.TargetId) && device.TargetId != "auto" && TestDevices.DeviceGrants.Allows(node, hash);

    /// <summary>Revalidates approval for the lifetime of a stream.</summary>
    /// <param name="node">Node profile.</param>
    /// <param name="hash">Authenticated Master identity.</param>
    /// <param name="folder">Selected workspace.</param>
    /// <param name="port">Approved listener.</param>
    /// <param name="stream">Secure stream.</param>
    /// <param name="ending">Connection lifetime.</param>
    /// <returns>The relay lifetime.</returns>
    private static async Task ForwardAsync(string node, string hash, string folder, int port, Stream stream, CancellationTokenSource ending)
    {
        var token = ending.Token;
        using var service = new TcpClient(AddressFamily.InterNetwork);
        await service.ConnectAsync(IPAddress.Loopback, port, token).ConfigureAwait(false);
        if (!PreviewGrants.Allows(node, folder, hash, port))
        {
            return;
        }

        await ReplyAsync(stream, [], token).ConfigureAwait(false);
        ending.CancelAfter(Timeout.InfiniteTimeSpan);
        var relay = PreviewClient.RelayAsync(service.GetStream(), stream, token);
        try
        {
            while (!relay.IsCompleted)
            {
                var delay = Task.Delay(TimeSpan.FromSeconds(1), token);
                if (await Task.WhenAny(relay, delay).ConfigureAwait(false) == relay || token.IsCancellationRequested || !PreviewGrants.Allows(node, folder, hash, port))
                {
                    break;
                }
            }
        }
        finally
        {
            await ending.CancelAsync().ConfigureAwait(false);
            await relay.ConfigureAwait(false);
        }
    }

    /// <summary>Confirms the request before switching protocols.</summary>
    /// <param name="stream">Secure stream.</param>
    /// <param name="ports">Approved listeners.</param>
    /// <param name="token">Stops the exchange.</param>
    /// <returns>Completion of the reply.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static Task ReplyAsync(Stream stream, int[] ports, CancellationToken token) =>
        Handshake.SendAsync(
            stream,
            MessageKind.PreviewReady,
            ports,
            static (buffer, values) =>
            {
                buffer.WriteCount(values.Length);
                foreach (var value in values)
                {
                    buffer.WriteCount(value);
                }
            },
            token);
}
