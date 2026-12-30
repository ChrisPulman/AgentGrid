// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Avalonia.Android;

namespace AgentGrid.Android;

/// <summary>Hosts Avalonia and requests notification access only after a user action.</summary>
[Activity(
    Label = "AgentGrid",
    MainLauncher = true,
    Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity
{
    /// <summary>Identifies the native permission request.</summary>
    private const int AlertPermissionRequest = 70;

    /// <summary>First Android API supporting modern capture sessions.</summary>
    private const int ScannerApi = 28;

    /// <summary>First Android API requiring runtime notification permission.</summary>
    private const int NotificationPermissionApi = 33;

    /// <summary>Tracks the foreground host without retaining an activity.</summary>
    private static readonly WeakReference<MainActivity> _current = new(null!);

    /// <summary>Gets whether notification permissions apply on this Android version.</summary>
    [SupportedOSPlatformGuard("android33.0")]
    private static bool RequiresNotificationPermission => OperatingSystem.IsAndroidVersionAtLeast(NotificationPermissionApi);

    /// <summary>Gets whether modern camera sessions are supported.</summary>
    [SupportedOSPlatformGuard("android28.0")]
    private static bool SupportsScanner => OperatingSystem.IsAndroidVersionAtLeast(ScannerApi);

    /// <summary>Requests optional alerts from the current foreground activity.</summary>
    public static void EnableAlerts()
    {
        if (_current.TryGetTarget(out var activity))
        {
            activity.RunOnUiThread(activity.RequestAlerts);
        }
    }

    /// <inheritdoc />
    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == AlertPermissionRequest && grantResults.Length > 0 && grantResults[0] == Permission.Granted)
        {
            AndroidPush.Enable(this);
        }
        else if (requestCode == AlertPermissionRequest)
        {
            AgentGrid.Mobile.PhoneRuntime.AlertError("Allow notifications in Android settings, then tap Enable alerts again.");
        }
    }

    /// <summary>Registers capture before Avalonia constructs the first pairing view.</summary>
    internal static void RegisterScanner()
    {
        if (SupportsScanner)
        {
            AgentGrid.Mobile.PhoneRuntime.SetScanner(ScanPairingAsync);
        }
    }

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        _current.SetTarget(this);
        base.OnCreate(savedInstanceState);
    }

    /// <summary>Starts a scan from the current foreground host.</summary>
    /// <returns>The scanned pairing payload or cancellation.</returns>
    [SupportedOSPlatform("android28.0")]
    private static Task<string?> ScanPairingAsync() => _current.TryGetTarget(out var host)
        ? QrScannerActivity.ScanAsync(host)
        : Task.FromResult<string?>(null);

    /// <summary>Requests permission after the user opts into alerts.</summary>
    private void RequestAlerts()
    {
        if (RequiresNotificationPermission
            && CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications], AlertPermissionRequest);
            return;
        }

        AndroidPush.Enable(this);
    }
}
