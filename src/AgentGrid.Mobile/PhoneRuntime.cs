// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using AgentGrid.Core.Mobile;
using AgentGrid.Core.Security;
using AgentGrid.Mobile.Client;
using AgentGrid.Mobile.Views;
using Avalonia.Threading;

namespace AgentGrid.Mobile;

/// <summary>Connects native notification callbacks to the current private mobile session.</summary>
public static class PhoneRuntime
{
    /// <summary>Coordinates callbacks before Avalonia has a dispatcher.</summary>
    private static readonly Lock Gate = new();

    /// <summary>The app process owns a single encrypted session.</summary>
    private static MobileSession? _session;

    /// <summary>The current visual root.</summary>
    private static PhoneView? _view;

    /// <summary>Requests OS authorization after an explicit tap.</summary>
    private static Action? _authorize;

    /// <summary>Native scanner registered before the first view.</summary>
    private static Func<Task<string?>>? _scan;

    /// <summary>Android's no-backup directory for locally imported public Firebase options.</summary>
    private static string? _androidFolder;

    /// <summary>Cold-start notification destination.</summary>
    private static (string Device, Guid Task)? _destination;

    /// <summary>Registration that arrived before the first view.</summary>
    private static (string Device, string Platform, string Token)? _registration;

    /// <summary>Pairing that initiated the native authorization prompt.</summary>
    private static string _requestingDevice = string.Empty;

    /// <summary>Gets the pairing with explicit permission to refresh its native registration.</summary>
    public static string AlertDevice => _session?.AlertDevice ?? string.Empty;

    /// <summary>Reports the Android keyboard top in physical screen pixels on the UI thread.</summary>
    /// <param name="top">Screen coordinate, or null when closed.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public static void KeyboardTop(int? top) => _view?.KeyboardTop(top);

    /// <summary>Provides the native QR scanner for an explicit user action.</summary>
    /// <param name="scan">Reads one code locally or returns null on cancellation.</param>
    public static void SetScanner(Func<Task<string?>> scan)
    {
        lock (Gate)
        {
            _scan = scan;
        }
    }

    /// <summary>Accepts the native authorization only for the requesting pairing.</summary>
    /// <returns>Whether the native provider may register a destination.</returns>
    public static bool ConfirmAlerts()
    {
        lock (Gate)
        {
            var device = _requestingDevice;
            _requestingDevice = string.Empty;
            try
            {
                return _session?.ConfirmAlerts(device) == true;
            }
            catch (InvalidOperationException)
            {
                AlertError("Could not save alert permission. Check phone storage and try again.");
                return false;
            }
        }
    }

    /// <summary>Loads encrypted mobile state using the OS-protected key.</summary>
    /// <param name="folder">App-private data folder.</param>
    /// <param name="key">Fresh copy of the device key, erased on return.</param>
    /// <param name="enableAlerts">Platform notification consent.</param>
    public static void Configure(string folder, byte[] key, Action enableAlerts)
    {
        try
        {
            lock (Gate)
            {
                _session ??= new(folder, key);
                _authorize = enableAlerts;
                _androidFolder = OperatingSystem.IsAndroid() ? folder : null;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Opens the phone's local Firebase client options if the user imported them.</summary>
    /// <returns>A caller-owned stream or null for packaged defaults.</returns>
    public static Stream? OpenAndroidOptions() => _androidFolder is { } folder ? FirebaseClientSettings.Open(folder) : null;

    /// <summary>Checks the distinct device and task fields without granting access.</summary>
    /// <param name="deviceId">Opaque pairing identifier from the Master.</param>
    /// <param name="taskId">Task identifier from the notification.</param>
    /// <param name="id">Parsed task identifier when the payload is valid.</param>
    /// <returns>Whether this is a well-formed task notification.</returns>
    public static bool TryReadAlert(string? deviceId, string? taskId, out Guid id)
    {
        id = Guid.Empty;
        return Secrets.IsDeviceId(deviceId) && Guid.TryParseExact(taskId, "D", out id) && id != Guid.Empty;
    }

    /// <summary>Handles a user tap without trusting a push payload as authorization.</summary>
    /// <param name="deviceId">Destination registration.</param>
    /// <param name="taskId">Conversation identifier.</param>
    public static void OpenTask(string deviceId, string taskId)
    {
        if (TryReadAlert(deviceId, taskId, out var id))
        {
            lock (Gate)
            {
                _destination = (deviceId, id);
                Dispatch();
            }
        }
    }

    /// <summary>Registers an opted-in push destination with the paired owner.</summary>
    /// <param name="platform">Mobile platform.</param>
    /// <param name="token">Platform registration token.</param>
    public static void RegisterPush(string platform, string token)
    {
        lock (Gate)
        {
            var device = AlertDevice;
            if (device.Length == 0 || string.IsNullOrWhiteSpace(token))
            {
                return;
            }

            _registration = (device, platform, token);
            Dispatch();
        }
    }

    /// <summary>Displays a non-sensitive platform diagnostic.</summary>
    /// <param name="safeMessage">Actionable status.</param>
    public static void AlertError(string safeMessage)
    {
        lock (Gate)
        {
            if (_view is not null)
            {
                Dispatcher.UIThread.Post(static message => _view?.AlertStatus((string)message!), safeMessage);
            }
        }
    }

    /// <summary>Creates the native root after secure storage is ready.</summary>
    /// <returns>The application surface.</returns>
    /// <exception cref="InvalidOperationException">The platform failed to configure storage.</exception>
    internal static PhoneView CreateView()
    {
        lock (Gate)
        {
            _view?.Dispose();
            _view = new(_session ?? throw new InvalidOperationException("The device key is unavailable."), _scan, _androidFolder);
            _view.EnableAlertsRequested += static (_, _) =>
            {
                lock (Gate)
                {
                    _requestingDevice = _session?.DeviceId ?? string.Empty;
                }

                _authorize?.Invoke();
            };
            Dispatch();
            return _view;
        }
    }

    /// <summary>Defers callbacks until the native view exists.</summary>
    private static void Dispatch()
    {
        if (_view is not null)
        {
            Dispatcher.UIThread.Post(static () => _ = ApplyAsync());
        }
    }

    /// <summary>Consumes pending native callbacks on the UI thread.</summary>
    /// <returns>Completion of the optional registration.</returns>
    private static async Task ApplyAsync()
    {
        (string Device, string Platform, string Token)? pending;
        lock (Gate)
        {
            pending = _registration;
            _registration = null;
            if (_destination is { } target && _session is { Paired: true } && target.Device == _session.DeviceId)
            {
                _view?.OpenTask(target.Task);
            }

            _destination = null;
        }

        if (pending is not { } alert || _session is not { Paired: true } session)
        {
            return;
        }

        try
        {
            var request = new MobileRequest("push") { Platform = alert.Platform, PushToken = alert.Token };
            var reply = await session.SendAsync(request, CancellationToken.None, alert.Device);
            _view?.AlertStatus(reply.Error.Length == 0 ? reply.Text : reply.Error);
        }
        catch (OperationCanceledException) when (alert.Device != session.AlertDevice)
        {
            return;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _view?.AlertStatus("Connect to the Master and enable alerts again.");
        }
    }
}
