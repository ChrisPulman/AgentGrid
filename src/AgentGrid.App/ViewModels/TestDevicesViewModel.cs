// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using AgentGrid.Core.Client;
using Avalonia.Media.Imaging;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns the live picture and one exclusive paired test device connection.</summary>
/// <param name="nodes">Online paired endpoints.</param>
/// <param name="attach">Stages an approved image in the draft.</param>
internal sealed partial class TestDevicesViewModel(
    Dictionary<string, NodeEndpoint> nodes,
    Action<string, IReadOnlyDictionary<string, byte[][]>> attach) : ViewModel, IAsyncDisposable
{
    /// <summary>Guidance when no device host is reachable.</summary>
    private const string NoHosts = "No paired host is online. Connect a node, then refresh the host list.";

    /// <summary>Key for a screenshot attachment.</summary>
    private const string FrameCommand = "frame";

    /// <summary>Lifetime of this window.</summary>
    private readonly CancellationTokenSource _closing = new();

    /// <summary>Stable identifiers for the last selected host.</summary>
    private readonly Dictionary<string, string> _targets = [];

    /// <summary>Lifetime of one connection.</summary>
    private CancellationTokenSource? _session;

    /// <summary>Current device channel.</summary>
    private IDeviceConnection? _client;

    /// <summary>Original screenshot bytes for explicit sharing.</summary>
    private byte[]? _png;

    /// <summary>Gets the available hosts.</summary>
    public string[] Hosts => [.. nodes.Keys];

    /// <summary>Gets the discovered targets.</summary>
    public string[] Targets => [.. _targets.Keys];

    /// <summary>Gets or sets the selected host.</summary>
    public string? Host
    {
        get;
        set
        {
            if (Locked || !Set(ref field, value))
            {
                return;
            }

            if (HasTask)
            {
                AgentNode = value;
            }

            ClearTargets();
            LocalChanged();
            Raise(nameof(CanDiscover));
            Status = "Discover available test devices on this host.";
        }
    }

    /// <summary>Gets or sets the selected device.</summary>
    public string? Target
    {
        get;
        set
        {
            if (Locked || !Set(ref field, value))
            {
                return;
            }

            Raise(nameof(Android));
            Raise(nameof(CanConnect));
            Raise(nameof(CanPickEmulator));
        }
    }

    /// <summary>Gets whether a paired host is available to query.</summary>
    public bool CanDiscover => !Locked && (ShowLocal || (Host is not null && nodes.ContainsKey(Host)));

    /// <summary>Gets whether the selected target belongs to the current inventory.</summary>
    public bool CanConnect => CanDiscover && Target is not null && _targets.ContainsKey(Target);

    /// <summary>Gets whether the selected device supports Android navigation keys.</summary>
    public bool Android => Target is not null && _targets.TryGetValue(Target, out var id) && id.StartsWith("android:", StringComparison.Ordinal);

    /// <summary>Gets whether discovery or a control operation is in progress.</summary>
    public bool Busy
    {
        get;
        private set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(Locked));
            Raise(nameof(CanDiscover));
            Raise(nameof(CanConnect));
            Raise(nameof(CanPickEmulator));
            Raise(nameof(CanRecommend));
            Raise(nameof(CanPickAuto));
            Raise(nameof(Ready));
        }
    }

    /// <summary>Gets whether a device is connected.</summary>
    public bool Connected => _client is not null;

    /// <summary>Gets whether selection is locked.</summary>
    public bool Locked => Busy || Connected;

    /// <summary>Gets the current device image.</summary>
    public Bitmap? Frame { get; private set => Set(ref field, value); }

    /// <summary>Gets setup guidance and connection state.</summary>
    public string Status { get; private set => Set(ref field, value); } =
        nodes.Count == 0 ? NoHosts : "Choose an online host to discover test devices.";

    /// <summary>Gets a fresh snapshot of authenticated online hosts.</summary>
    internal Func<Dictionary<string, NodeEndpoint>>? ReadHosts { get; init; }

    /// <summary>Gets the inventory operation.</summary>
    internal Func<NodeEndpoint, CancellationToken, Task<(DeviceTarget[] Targets, string Notice)>> Discover { get; init; } = DeviceClient.DiscoverAsync;

    /// <summary>Gets the exclusive connection factory.</summary>
    internal Func<NodeEndpoint, string, CancellationToken, Task<IDeviceConnection>> Open { get; init; } =
        static async (endpoint, id, token) => await DeviceClient.OpenAsync(endpoint, id, token);

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync();
        await DisconnectAsync();
        _closing.Dispose();
    }

    /// <summary>Refreshes idle connections and discards inventory from the previous snapshot.</summary>
    internal void RefreshHosts()
    {
        if (Locked || ReadHosts is null)
        {
            return;
        }

        var snapshot = ReadHosts();
        var keep = Host is { } name && nodes.TryGetValue(name, out var before)
            && snapshot.TryGetValue(name, out var after) && before.Fingerprint == after.Fingerprint ? name : null;
        Host = null;
        AgentNode = null;
        nodes.Clear();
        foreach (var entry in snapshot)
        {
            nodes.Add(entry.Key, entry.Value);
        }

        Raise(nameof(Hosts));
        Host = keep;
        LocalChanged();
        Raise(nameof(CanDiscover));
        if (Host is null)
        {
            Status = nodes.Count == 0 ? NoHosts : "Choose an online host to discover test devices.";
        }
    }

    /// <summary>Requests a fresh inventory from the selected host.</summary>
    /// <returns>Discovery completion.</returns>
    internal async Task DiscoverAsync()
    {
        if (!CanDiscover)
        {
            return;
        }

        ClearTargets();
        Busy = true;
        Status = "Checking device permissions and platform tools…";
        try
        {
            if (ShowLocal)
            {
                await ScanLocalAsync();
                if (!IsLocalHost || !LocalAllowed)
                {
                    Status = IsLocalHost ? "Allow local device access to connect to running devices." : NoHosts;
                    return;
                }
            }

            if (Host is null || !nodes.TryGetValue(Host, out var endpoint))
            {
                return;
            }

            var (targets, notice) = await Discover(endpoint, _closing.Token);
            SetInventory(targets, notice);
        }
        catch (Exception error) when (Handled(error))
        {
            Status = ShowLocal
                ? "Check the local node, device access and platform tools, then discover again."
                : "Discovery unavailable. Check pairing and run agentgrid-node test-devices allow on the device host for this Master.";
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Acquires the selected target and starts live view.</summary>
    /// <returns>Connection result.</returns>
    internal async Task ConnectAsync()
    {
        if (Locked || Host is null || Target is null || !nodes.TryGetValue(Host, out var endpoint) || !_targets.TryGetValue(Target, out var id))
        {
            Status = "Choose a host and a discovered device first.";
            return;
        }

        Busy = true;
        Status = "Requesting exclusive access…";
        var session = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _session = session;
        try
        {
            var client = await Open(endpoint, id, session.Token);
            if (_session != session)
            {
                await client.DisposeAsync();
                return;
            }

            _client = client;
            Raise(nameof(Connected));
            Status = "Connected. Tap or drag on the live image.";
            _ = StreamAsync(client, session.Token);
        }
        catch (Exception error) when (Handled(error))
        {
            if (_session == session)
            {
                await DisconnectAsync();
                Status = "Device unavailable. Check authorization, platform tools and other active sessions.";
            }
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Ends grants, interrupts outstanding requests and releases the lease.</summary>
    /// <returns>Disconnection completion.</returns>
    internal async Task DisconnectAsync()
    {
        Stop();
        var client = _client;
        _client = null;
        var session = _session;
        _session = null;
        if (session is not null)
        {
            await session.CancelAsync();
            session.Dispose();
        }

        ReplaceFrame(null, null);
        Raise(nameof(Connected));
        Raise(nameof(Locked));
        Raise(nameof(CanDiscover));
        Raise(nameof(CanConnect));
        Raise(nameof(CanPickEmulator));
        Raise(nameof(CanRecommend));
        Raise(nameof(CanPickAuto));
        TaskStatus = string.Empty;
        Status = "Disconnected.";
        if (client is null)
        {
            return;
        }

        try
        {
            await client.DisposeAsync();
        }
        catch (Exception error) when (Handled(error))
        {
            Status = "Device connection lost.";
        }
    }

    /// <summary>Applies a gesture or rotation from the local owner.</summary>
    /// <param name="command">Control operation.</param>
    /// <returns>Input completion.</returns>
    internal async Task InputAsync(string command)
    {
        if (Pending || Busy || _client is not { } client || _session is null || command == FrameCommand || !AllowsInput(command))
        {
            return;
        }

        Busy = true;
        try
        {
            _ = await client.ExecuteAsync(command, _session.Token);
            _ = TrackRotation(client, command);
        }
        catch (Exception error) when (Handled(error))
        {
            await LostAsync(client);
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Attaches the exact displayed image to the unsent prompt.</summary>
    internal void Attach()
    {
        if (_png is not { } png)
        {
            return;
        }

        try
        {
            attach("Test device screenshot", new Dictionary<string, byte[][]> { ["screenshot"] = [png] });
            Status = "Screenshot added to the draft.";
        }
        catch (Exception error) when (Handled(error))
        {
            Status = "Could not stage this screenshot. Check disk access.";
        }
    }

    /// <summary>Recognizes device and transport failures.</summary>
    /// <param name="error">Failure to check.</param>
    /// <returns>Whether the connection can be retried.</returns>
    private static bool Handled(Exception error) => error is IOException or InvalidDataException or InvalidOperationException or ArgumentException
        or OperationCanceledException or UnauthorizedAccessException or System.Net.Sockets.SocketException or System.Security.Authentication.AuthenticationException;

    /// <summary>Validates image dimensions before decoding untrusted pixels.</summary>
    /// <param name="png">Encoded data.</param>
    /// <returns>Whether dimensions fit the image budget.</returns>
    private static bool Fits(byte[] png)
    {
        const int chunkOffset = 12;
        const int widthOffset = 16;
        const int heightOffset = 20;
        const int header = 24;
        const int maxPixels = 16_777_216;
        if (png.Length < header || !DeviceFrame.IsPng(png) || !png.AsSpan(chunkOffset, sizeof(int)).SequenceEqual("IHDR"u8))
        {
            return false;
        }

        var width = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(widthOffset));
        var height = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(heightOffset));
        return (ulong)width * height is > 0 and <= maxPixels;
    }

    /// <summary>Invalidates the previous host inventory.</summary>
    private void ClearTargets()
    {
        Target = null;
        _targets.Clear();
        Raise(nameof(CanRecommend));
        Raise(nameof(CanPickAuto));
        Raise(nameof(Targets));
    }

    /// <summary>Polls without overlapping captures, pausing on an exact review.</summary>
    /// <param name="client">Connection generation.</param>
    /// <param name="token">Session lifetime.</param>
    /// <returns>Stream lifetime.</returns>
    /// <exception cref="InvalidDataException">Invalid image.</exception>
    private async Task StreamAsync(IDeviceConnection client, CancellationToken token)
    {
        const int interval = 400;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(interval));
        try
        {
            do
            {
                if (Pending || Busy)
                {
                    continue;
                }

                var png = await client.ExecuteAsync(FrameCommand, token);
                if (Pending || client != _client)
                {
                    continue;
                }

                if (!Fits(png))
                {
                    throw new InvalidDataException("Invalid device image.");
                }

                await using var stream = new MemoryStream(png, writable: false);
                ReplaceFrame(new(stream), png);
            }
            while (await timer.WaitForNextTickAsync(token));
        }
        catch (Exception error) when (Handled(error))
        {
            await LostAsync(client);
        }
    }

    /// <summary>Releases the previous decoded frame.</summary>
    /// <param name="image">Next local image.</param>
    /// <param name="png">Exact encoded data.</param>
    private void ReplaceFrame(Bitmap? image, byte[]? png)
    {
        var old = Frame;
        _png = png;
        Frame = image;
        CheckRotation(image);
        old?.Dispose();
        Raise(nameof(Ready));
    }

    /// <summary>Releases a disconnected session without affecting newer sessions.</summary>
    /// <param name="client">Lost connection.</param>
    /// <returns>Cleanup.</returns>
    private async Task LostAsync(IDeviceConnection client)
    {
        if (_client != client)
        {
            return;
        }

        await DisconnectAsync();
        Status = "Device connection lost. Check permissions and rediscover the device.";
    }

    /// <summary>Restricts Android navigation and long presses to Android sessions.</summary>
    /// <param name="command">The requested action.</param>
    /// <returns>Whether the target supports the action.</returns>
    private bool AllowsInput(string command) =>
        DeviceFrame.Allows(command) && (Android || !DeviceFrame.IsAndroidAction(command));

    /// <summary>Restores the selected running device from a fresh authorized inventory.</summary>
    /// <param name="targets">Available devices.</param>
    /// <param name="notice">Platform guidance.</param>
    private void SetInventory(DeviceTarget[] targets, string notice)
    {
        foreach (var item in targets)
        {
            _targets[$"{item.Name}  ·  {item.Id}"] = item.Id;
        }

        Busy = false;
        Raise(nameof(Targets));
        if (Previous is { } saved && saved.Host == Host)
        {
            Target = Array.Find(Targets, label => _targets[label] == saved.Id);
        }

        if (Target is null && _targets.Count == 1 && Previous is null)
        {
            Target = Targets[0];
        }

        Status = $"{_targets.Count} available. {notice}".Trim();
    }
}
