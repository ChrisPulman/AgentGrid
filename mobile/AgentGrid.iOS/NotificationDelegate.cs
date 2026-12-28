// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Mobile;
using Foundation;
using UIKit;
using UserNotifications;

namespace AgentGrid.iOS;

/// <summary>Handles only explicit taps on this app's remote task alerts.</summary>
internal sealed class NotificationDelegate : UNUserNotificationCenterDelegate
{
    /// <inheritdoc />
    public override void WillPresentNotification(UNUserNotificationCenter center, UNNotification notification, Action<UNNotificationPresentationOptions> completionHandler) =>
        completionHandler(UNNotificationPresentationOptions.None);

    /// <inheritdoc />
    public override void DidReceiveNotificationResponse(UNUserNotificationCenter center, UNNotificationResponse response, Action completionHandler)
    {
        try
        {
            var request = response.Notification.Request;
            if (!response.IsDefaultAction
                || request.Trigger is not UNPushNotificationTrigger
                || request.Content.CategoryIdentifier != "AGENTGRID_TASK")
            {
                return;
            }

            var payload = request.Content.UserInfo;
            using var deviceKey = new NSString("deviceId");
            using var taskKey = new NSString("taskId");
            if (payload[deviceKey] is NSString deviceId && payload[taskKey] is NSString taskId
                && IsIdentifier(deviceId.ToString()) && IsIdentifier(taskId.ToString()))
            {
                UIApplication.SharedApplication.BeginInvokeOnMainThread(() => PhoneRuntime.OpenTask(deviceId.ToString(), taskId.ToString()));
            }
        }
        finally
        {
            completionHandler();
        }
    }

    /// <summary>Checks a bounded task navigation identifier.</summary>
    /// <param name="value">The untrusted payload value.</param>
    /// <returns>Whether the value can be forwarded for authorization.</returns>
    private static bool IsIdentifier(string value)
    {
        const int maximumIdentifierLength = 256;
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximumIdentifierLength)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        return true;
    }
}
