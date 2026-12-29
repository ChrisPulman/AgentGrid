// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using AgentGrid.Mobile;
using Avalonia;
using Avalonia.iOS;
using Foundation;
using UIKit;
using UserNotifications;

namespace AgentGrid.iOS;

/// <summary>Connects the native iOS lifecycle to the phone application.</summary>
[Register("AppDelegate")]
[DebuggerDisplay("AgentGrid iOS application delegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<MobileApplication>
{
    /// <summary>Retains the native notification delegate.</summary>
    private readonly NotificationDelegate _notifications = new();

    /// <summary>Submits the APNs token to the paired endpoint.</summary>
    /// <param name="application">The native application.</param>
    /// <param name="deviceToken">The current APNs device token.</param>
    [Export("application:didRegisterForRemoteNotificationsWithDeviceToken:")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void RegisteredForRemoteNotifications(UIApplication application, NSData deviceToken) =>
        PhoneRuntime.RegisterPush("ios", Convert.ToHexString(deviceToken.ToArray()).ToLowerInvariant());

    /// <summary>Reports a safe registration failure.</summary>
    /// <param name="application">The native application.</param>
    /// <param name="error">The native registration error.</param>
    [Export("application:didFailToRegisterForRemoteNotificationsWithError:")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void FailedToRegisterForRemoteNotifications(UIApplication application, NSError error) =>
        PhoneRuntime.AlertError("Apple push registration failed. Check your connection and app provisioning, then enable alerts again.");

    /// <inheritdoc />
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        UNUserNotificationCenter.Current.Delegate = _notifications;
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgentGrid");
        PhoneRuntime.Configure(folder, DeviceKeyStore.LoadOrCreate(), EnableAlerts);
        PhoneRuntime.SetScanner(QrScanner.ScanAsync);
        if (PhoneRuntime.AlertDevice.Length > 0)
        {
            UNUserNotificationCenter.Current.GetNotificationSettings(static settings =>
            {
                if (settings.AuthorizationStatus == UNAuthorizationStatus.Authorized)
                {
                    UIApplication.SharedApplication.BeginInvokeOnMainThread(UIApplication.SharedApplication.RegisterForRemoteNotifications);
                }
            });
        }

        return base.CustomizeAppBuilder(builder);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _notifications.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Requests permission when the user enables alerts.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void EnableAlerts() =>
        UNUserNotificationCenter.Current.RequestAuthorization(UNAuthorizationOptions.Alert | UNAuthorizationOptions.Sound | UNAuthorizationOptions.Badge, static (granted, error) =>
        {
            if (!granted || error is not null)
            {
                PhoneRuntime.AlertError("Notifications are unavailable. Allow AgentGrid notifications in iOS Settings and try again.");
                return;
            }

            if (PhoneRuntime.ConfirmAlerts())
            {
                UIApplication.SharedApplication.BeginInvokeOnMainThread(UIApplication.SharedApplication.RegisterForRemoteNotifications);
            }
        });
}
