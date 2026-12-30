// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Mobile;
using Android.Content;
using Android.Gms.Tasks;
using Firebase;
using Firebase.Messaging;

namespace AgentGrid.Android;

/// <summary>Controls explicit FCM opt-in and refreshes the registered token.</summary>
internal static class AndroidPush
{
    /// <summary>Refreshes registration after application startup.</summary>
    /// <param name="context">The Android context.</param>
    internal static void Restore(Context context)
    {
        if (PhoneRuntime.AlertDevice.Length > 0)
        {
            Start(context);
        }
    }

    /// <summary>Persists opt-in and starts registration.</summary>
    /// <param name="context">The Android context.</param>
    internal static void Enable(Context context)
    {
        if (PhoneRuntime.ConfirmAlerts())
        {
            Start(context);
        }
    }

    /// <summary>Initializes optional Firebase and refreshes registration.</summary>
    /// <param name="context">The Android context.</param>
    private static void Start(Context context)
    {
        try
        {
            if (!InitializeFirebase(context))
            {
                PhoneRuntime.AlertError("Open Notifications and choose the Android google-services.json from your Firebase project.");
                return;
            }

            FirebaseMessaging.Instance.AutoInitEnabled = true;
            _ = FirebaseMessaging.Instance.Register().AddOnCompleteListener(new RegistrationListener());
        }
        catch (Exception)
        {
            PhoneRuntime.AlertError("Android alert registration failed. You can retry enabling alerts.");
        }
    }

    /// <summary>Loads locally provisioned Firebase client options.</summary>
    /// <param name="context">The Android context.</param>
    /// <returns>Whether Firebase is available.</returns>
    private static bool InitializeFirebase(Context context)
    {
        if (FirebaseApp.GetApps(context).Count > 0)
        {
            return true;
        }

        using var stream = PhoneRuntime.OpenAndroidOptions() ?? PackagedOptions(context);
        if (stream is null)
        {
            return false;
        }

        using var document = System.Text.Json.JsonDocument.Parse(stream);
        var root = document.RootElement;
        using var builder = new FirebaseOptions.Builder();
        using var options = builder.SetApplicationId(root.GetProperty("applicationId").GetString()!)!
            .SetApiKey(root.GetProperty("apiKey").GetString()!)!
            .SetProjectId(root.GetProperty("projectId").GetString()!)!
            .SetGcmSenderId(root.GetProperty("senderId").GetString()!)!.Build();
        return FirebaseApp.InitializeApp(context, options) is not null;
    }

    /// <summary>Uses compiled client options when no local configuration is present.</summary>
    /// <param name="context">The Android application.</param>
    /// <returns>Bundled public configuration, if any.</returns>
    private static Stream? PackagedOptions(Context context)
    {
        const string file = "firebase-options.local.json";
        return context.Assets?.List(string.Empty)?.Contains(file, StringComparer.Ordinal) == true ? context.Assets.Open(file) : null;
    }

    /// <summary>Forwards asynchronous registration without exposing native errors.</summary>
    private sealed class RegistrationListener : Java.Lang.Object, IOnCompleteListener
    {
        /// <inheritdoc />
        public void OnComplete(global::Android.Gms.Tasks.Task task)
        {
            if (!task.IsSuccessful)
            {
                PhoneRuntime.AlertError("Android alert registration failed. You can retry enabling alerts.");
            }
        }
    }
}
