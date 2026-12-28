// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Mobile;
using Android.App;
using Android.Content;
using Android.OS;

namespace AgentGrid.Android;

/// <summary>Accepts only explicit immutable app-created notification pending intents.</summary>
[Activity(Exported = false, NoHistory = true, ExcludeFromRecents = true)]
public sealed class NotificationTapActivity : Activity
{
    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var deviceId = Intent?.GetStringExtra("deviceId");
        var taskId = Intent?.GetStringExtra("taskId");
        if (Intent?.Data?.Scheme == "agentgrid-internal"
            && AlertMessagingService.ValidIdentifier(deviceId) && AlertMessagingService.ValidIdentifier(taskId))
        {
            PhoneRuntime.OpenTask(deviceId!, taskId!);
        }

        using var main = new Intent(this, typeof(MainActivity));
        _ = main.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        StartActivity(main);
        Finish();
    }
}
