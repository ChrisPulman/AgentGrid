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
    /// <summary>Checks persisted user consent.</summary>
    /// <param name="context">The Android context.</param>
    /// <returns>Whether alerts were enabled.</returns>
    internal static bool Enabled(Context context) =>
        context.GetSharedPreferences("alerts", FileCreationMode.Private)?.GetBoolean("enabled", false) == true;

    /// <summary>Refreshes registration after application startup.</summary>
    /// <param name="context">The Android context.</param>
    internal static void Restore(Context context)
    {
        if (Enabled(context))
        {
            Start(context);
        }
    }

    /// <summary>Persists opt-in and starts registration.</summary>
    /// <param name="context">The Android context.</param>
    internal static void Enable(Context context)
    {
        using var preferences = context.GetSharedPreferences("alerts", FileCreationMode.Private);
        using var editor = preferences?.Edit();
        editor?.PutBoolean("enabled", true)?.Apply();
        Start(context);
    }

    /// <summary>Forwards registration changes to the authenticated phone runtime.</summary>
    /// <param name="context">The Android context.</param>
    /// <param name="token">The registration identifier.</param>
    internal static void Register(Context context, string token)
    {
        if (Enabled(context) && !string.IsNullOrWhiteSpace(token))
        {
            PhoneRuntime.RegisterPush("android", token);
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
                PhoneRuntime.AlertError("Android alerts are unavailable until Firebase is configured.");
                return;
            }

            FirebaseMessaging.Instance.AutoInitEnabled = true;
            _ = FirebaseMessaging.Instance.GetToken().AddOnCompleteListener(new TokenListener(context));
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

        if (context.Assets?.List(string.Empty)?.Contains("firebase-options.local.json", StringComparer.Ordinal) != true)
        {
            return false;
        }

        using var stream = context.Assets.Open("firebase-options.local.json");
        using var document = System.Text.Json.JsonDocument.Parse(stream);
        var root = document.RootElement;
        using var builder = new FirebaseOptions.Builder();
        using var options = builder.SetApplicationId(root.GetProperty("applicationId").GetString()!)!
            .SetApiKey(root.GetProperty("apiKey").GetString()!)!
            .SetProjectId(root.GetProperty("projectId").GetString()!)!
            .SetGcmSenderId(root.GetProperty("senderId").GetString()!)!.Build();
        return FirebaseApp.InitializeApp(context, options) is not null;
    }

    /// <summary>Forwards asynchronous registration without exposing native errors.</summary>
    /// <param name="context">The Android context.</param>
    private sealed class TokenListener(Context context) : Java.Lang.Object, IOnCompleteListener
    {
        /// <inheritdoc />
        public void OnComplete(global::Android.Gms.Tasks.Task task)
        {
            if (task.IsSuccessful && task.Result?.ToString() is { Length: > 0 } token)
            {
                Register(context, token);
            }
            else
            {
                PhoneRuntime.AlertError("Android alert registration failed. You can retry enabling alerts.");
            }
        }
    }
}
