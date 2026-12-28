// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Firebase.Messaging;

namespace AgentGrid.Android;

/// <summary>Receives data-only FCM alerts without rendering server-supplied previews.</summary>
[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public sealed class AlertMessagingService : FirebaseMessagingService
{
    /// <summary>First Android API requiring runtime notification permission.</summary>
    private const int NotificationPermissionApi = 33;

    /// <summary>Gets whether notification permissions apply on this Android version.</summary>
    [SupportedOSPlatformGuard("android33.0")]
    private static bool RequiresNotificationPermission => OperatingSystem.IsAndroidVersionAtLeast(NotificationPermissionApi);

    /// <inheritdoc />
    public override void OnRegistered(string installationId) => AndroidPush.Register(this, installationId);

    /// <inheritdoc />
    public override void OnMessageReceived(RemoteMessage message)
    {
        if (!AndroidPush.Enabled(this) || message.GetNotification() is not null
            || !message.Data.TryGetValue("deviceId", out var deviceId)
            || !message.Data.TryGetValue("taskId", out var taskId)
            || !ValidIdentifier(deviceId) || !ValidIdentifier(taskId))
        {
            return;
        }

        if (RequiresNotificationPermission
            && CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            return;
        }

        ShowAlert(deviceId, taskId);
    }

    /// <summary>Checks the opaque task identifier format.</summary>
    /// <param name="value">The supplied identifier.</param>
    /// <returns>Whether it is a supported identifier.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool ValidIdentifier(string? value) => Guid.TryParse(value, out _);

    /// <summary>Posts a fixed generic preview with an explicit private tap destination.</summary>
    /// <param name="deviceId">The paired device identifier.</param>
    /// <param name="taskId">The task identifier.</param>
    private void ShowAlert(string deviceId, string taskId)
    {
        using var manager = (NotificationManager?)GetSystemService(NotificationService);
        if (manager is null || !manager.AreNotificationsEnabled())
        {
            return;
        }

        using var channel = new NotificationChannel("tasks", "Task alerts", NotificationImportance.Default);
        channel.LockscreenVisibility = NotificationVisibility.Secret;
        manager.CreateNotificationChannel(channel);
        using var intent = new Intent(this, typeof(NotificationTapActivity));
        _ = intent.SetData(global::Android.Net.Uri.Parse($"agentgrid-internal://alert/{Guid.NewGuid():N}"))!
            .PutExtra(nameof(deviceId), deviceId)!
            .PutExtra(nameof(taskId), taskId);
        using var pending = PendingIntent.GetActivity(this, 0, intent, PendingIntentFlags.Immutable | PendingIntentFlags.OneShot);
        using var builder = new Notification.Builder(this, "tasks");
        using var notification = builder.SetSmallIcon(Resource.Drawable.icon)!
            .SetContentTitle("AgentGrid")!.SetContentText("A task needs your attention.")!
            .SetVisibility(NotificationVisibility.Secret)!.SetAutoCancel(true)!.SetContentIntent(pending)!.Build();
        manager.Notify(Guid.NewGuid().ToString("N"), 0, notification);
    }
}
