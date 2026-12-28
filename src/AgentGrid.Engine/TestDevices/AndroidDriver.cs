// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using AgentGrid.Core.Client;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Controls authorized Android transports through the installed Android platform tools.</summary>
internal sealed class AndroidDriver : IDeviceDriver
{
    /// <summary>The device identifier namespace.</summary>
    private const string DevicePrefix = "android:";

    /// <summary>The largest supported serial encoding.</summary>
    private const int MaximumSerialLength = 256;

    /// <summary>The bounded process runner.</summary>
    private readonly Func<string, string[], CancellationToken, Task<byte[]>> _run;

    /// <summary>Initializes a new instance of the <see cref="AndroidDriver"/> class.</summary>
    internal AndroidDriver()
        : this(DeviceProcess.RunAsync)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="AndroidDriver"/> class.</summary>
    /// <param name="run">The process runner.</param>
    internal AndroidDriver(Func<string, string[], CancellationToken, Task<byte[]>> run) => _run = run;

    /// <inheritdoc/>
    public async Task<DeviceInventory> DiscoverAsync(CancellationToken token)
    {
        var devices = await ReadDevicesAsync(token).ConfigureAwait(false);
        var targets = new DeviceTarget[devices.Count];
        for (var i = 0; i < targets.Length; i++)
        {
            targets[i] = new($"android:{devices[i].Serial}", devices[i].Name);
        }

        return new(targets, targets.Length == 0 ? "No authorized Android devices. Connect a device and authorize USB debugging." : string.Empty);
    }

    /// <inheritdoc/>
    public async Task<IDeviceSession> OpenAsync(string id, CancellationToken token)
    {
        if (!id.StartsWith(DevicePrefix, StringComparison.Ordinal) || !ValidSerial(id[DevicePrefix.Length..]))
        {
            throw new ArgumentException("Invalid Android device identifier.", nameof(id));
        }

        var devices = await ReadDevicesAsync(token).ConfigureAwait(false);
        foreach (var device in devices)
        {
            if (device.Serial != id[DevicePrefix.Length..])
            {
                continue;
            }

            var session = new AndroidSession(this, device);
            await session.InitializeAsync(token).ConfigureAwait(false);
            return session;
        }

        throw new IOException("The selected Android device is no longer authorized or connected.");
    }

    /// <summary>Validates a device serial independently of adb output.</summary>
    /// <param name="serial">The proposed serial.</param>
    /// <returns>Whether the serial contains only supported characters.</returns>
    private static bool ValidSerial(string serial)
    {
        if (serial.Length is 0 or > MaximumSerialLength || serial[0] == '-')
        {
            return false;
        }

        foreach (var character in serial)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or '.' or ':'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Reads transport metadata from one authorized device line.</summary>
    /// <param name="fields">The whitespace-delimited device fields.</param>
    /// <returns>The transport, or null when targeting metadata is absent.</returns>
    private static AndroidDevice? ParseDevice(string[] fields)
    {
        const string transportPrefix = "transport_id:";
        const string modelPrefix = "model:";
        string? transport = null;
        var name = fields[0];
        foreach (var field in fields)
        {
            if (field.StartsWith(transportPrefix, StringComparison.Ordinal)
                && int.TryParse(field.AsSpan(transportPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var transportId)
                && transportId > 0)
            {
                transport = transportId.ToString(CultureInfo.InvariantCulture);
            }
            else if (field.StartsWith(modelPrefix, StringComparison.Ordinal))
            {
                name = field[modelPrefix.Length..].Replace('_', ' ');
            }
        }

        return transport is null ? null : new(fields[0], transport, name);
    }

    /// <summary>Reads authorized transports from adb.</summary>
    /// <param name="token">Cancels discovery.</param>
    /// <returns>The authorized transports.</returns>
    private async Task<List<AndroidDevice>> ReadDevicesAsync(CancellationToken token)
    {
        var output = Encoding.UTF8.GetString(await _run("adb", ["devices", "-l"], token).ConfigureAwait(false));
        var devices = new List<AndroidDevice>();
        var serials = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in output.Split('\n'))
        {
            var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 3 || fields[1] != "device" || !ValidSerial(fields[0]))
            {
                continue;
            }

            var device = ParseDevice(fields);
            if (device is not null && serials.Add(fields[0]))
            {
                devices.Add(device);
            }
        }

        return devices;
    }

    /// <summary>A session bound to one observed transport.</summary>
    /// <param name="owner">The owning driver.</param>
    /// <param name="device">The observed authorized transport.</param>
    private sealed class AndroidSession(AndroidDriver owner, AndroidDevice device) : IDeviceSession
    {
        /// <summary>The adb remote shell verb.</summary>
        private const string Shell = "shell";

        /// <summary>Android input service.</summary>
        private const string Input = "input";

        /// <summary>The window-manager rotation command.</summary>
        private const string UserRotation = "user-rotation";

        /// <summary>The adb targeting argument count.</summary>
        private const int TargetPrefixLength = 2;

        /// <summary>The original restorable rotation arguments.</summary>
        private string[]? _priorRotation;

        /// <summary>Whether this session requested a rotation change.</summary>
        private bool _changedRotation;

        /// <summary>Whether disconnect has begun.</summary>
        private int _disposed;

        /// <inheritdoc/>
        public async Task<byte[]> ExecuteAsync(string command, CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (!DeviceFrame.Allows(command))
            {
                throw new ArgumentException("Unsupported Android device command.", nameof(command));
            }

            if (command == "frame")
            {
                return await RunAsync(["exec-out", "screencap", "-p"], token).ConfigureAwait(false);
            }

            var key = command switch
            {
                "back" => "KEYCODE_BACK",
                "home" => "KEYCODE_HOME",
                "recents" => "KEYCODE_APP_SWITCH",
                _ => null,
            };
            if (key is not null)
            {
                _ = await RunAsync([Shell, Input, "keyevent", key], token).ConfigureAwait(false);
                return [];
            }

            if (command is "portrait" or "landscape")
            {
                if (_priorRotation is null)
                {
                    throw new IOException("Android did not report a restorable user rotation state.");
                }

                _changedRotation = true;
                _ = await RunAsync([Shell, "wm", UserRotation, "lock", command == "portrait" ? "0" : "1"], token).ConfigureAwait(false);
                return [];
            }

            var parts = command.Split(' ');
            if (parts[0] == "hold")
            {
                _ = await RunAsync([Shell, Input, "swipe", parts[1], parts[2], parts[1], parts[2], "650"], token).ConfigureAwait(false);
                return [];
            }

            _ = await RunAsync([Shell, Input, .. parts], token).ConfigureAwait(false);
            return [];
        }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            if (!_changedRotation || _priorRotation is null)
            {
                return;
            }

            _ = await RunAsync([Shell, "wm", UserRotation, .. _priorRotation], CancellationToken.None).ConfigureAwait(false);
        }

        /// <summary>Captures the original orientation policy.</summary>
        /// <param name="token">Cancels initialization.</param>
        /// <returns>The initialization operation.</returns>
        internal async Task InitializeAsync(CancellationToken token)
        {
            const int maximumRotation = 3;
            var rotation = Encoding.UTF8.GetString(await RunAsync([Shell, "wm", UserRotation], token).ConfigureAwait(false)).Trim();
            var parts = rotation.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1 && parts[0] == "free")
            {
                _priorRotation = ["free"];
            }
            else if (parts.Length == TargetPrefixLength && parts[0] == "lock"
                && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                && value is >= 0 and <= maximumRotation)
            {
                _priorRotation = ["lock", value.ToString(CultureInfo.InvariantCulture)];
            }
        }

        /// <summary>Revalidates the observed transport and executes a targeted command.</summary>
        /// <param name="arguments">The fixed command arguments.</param>
        /// <param name="token">Cancels the command.</param>
        /// <returns>The binary standard output.</returns>
        /// <exception cref="IOException">The original transport is unavailable.</exception>
        private async Task<byte[]> RunAsync(string[] arguments, CancellationToken token)
        {
            var devices = await owner.ReadDevicesAsync(token).ConfigureAwait(false);
            var found = false;
            foreach (var current in devices)
            {
                found |= current.Serial == device.Serial && current.Transport == device.Transport;
            }

            if (!found)
            {
                throw new IOException("Android transport disconnected or changed. Select the device again.");
            }

            var targeted = new string[arguments.Length + TargetPrefixLength];
            targeted[0] = "-t";
            targeted[1] = device.Transport;
            arguments.CopyTo(targeted, TargetPrefixLength);
            return await owner._run("adb", targeted, token).ConfigureAwait(false);
        }
    }

    /// <summary>An authorized adb transport.</summary>
    /// <param name="Serial">The stable device serial.</param>
    /// <param name="Transport">The current adb transport identifier.</param>
    /// <param name="Name">The display name.</param>
    private sealed record AndroidDevice(string Serial, string Transport, string Name);
}
