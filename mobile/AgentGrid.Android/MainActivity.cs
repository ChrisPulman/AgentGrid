// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia.Android;

namespace AgentGrid.Android;

/// <summary>Hosts Avalonia and requests notification access only after a user action.</summary>
[System.Diagnostics.DebuggerDisplay("AgentGrid phone, finishing = {IsFinishing}")]
[Activity(
    Label = "AgentGrid",
    MainLauncher = true,
    Exported = true,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity
{
    /// <summary>Identifies the native permission request.</summary>
    private const int AlertPermissionRequest = 70;

    /// <summary>First Android API supporting modern capture sessions.</summary>
    private const int ScannerApi = 28;

    /// <summary>First Android API requiring runtime notification permission.</summary>
    private const int NotificationPermissionApi = 33;

    /// <summary>First Android API supporting keyboard insets.</summary>
    private const int ImeApi = 30;

    /// <summary>Tracks the foreground host without retaining an activity.</summary>
    private static readonly WeakReference<MainActivity> _current = new(null!);

    /// <summary>Window origin in screen pixels.</summary>
    private readonly int[] _origin = new int[2];

    /// <summary>Gets whether the keyboard inset is available.</summary>
    [SupportedOSPlatformGuard("android30.0")]
    private static bool SupportsImeInsets => OperatingSystem.IsAndroidVersionAtLeast(ImeApi);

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
        if (Window?.DecorView.ViewTreeObserver is { } observer)
        {
            observer.GlobalLayout += OnWindowLayout;
        }
    }

    /// <inheritdoc />
    protected override void OnDestroy()
    {
        if (Window?.DecorView.ViewTreeObserver is { IsAlive: true } observer)
        {
            observer.GlobalLayout -= OnWindowLayout;
        }

        base.OnDestroy();
    }

    /// <summary>Starts a scan from the current foreground host.</summary>
    /// <returns>The scanned pairing payload or cancellation.</returns>
    [SupportedOSPlatform("android28.0")]
    private static Task<string?> ScanPairingAsync() => _current.TryGetTarget(out var host)
        ? QrScannerActivity.ScanAsync(host)
        : Task.FromResult<string?>(null);

    /// <summary>Reports the docked keyboard in screen pixels on edge-to-edge Android windows.</summary>
    /// <param name="sender">The window observer.</param>
    /// <param name="args">Layout event.</param>
    private void OnWindowLayout(object? sender, EventArgs args)
    {
        if (!SupportsImeInsets || Window?.DecorView is not { RootWindowInsets: { } insets } root)
        {
            return;
        }

        var height = insets.GetInsets(WindowInsets.Type.Ime())?.Bottom ?? 0;
        root.GetLocationOnScreen(_origin);
        AgentGrid.Mobile.PhoneRuntime.KeyboardTop(height > 0 ? _origin[1] + root.Height - height : null);
    }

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
