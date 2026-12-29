// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Mobile;
using Android.App;
using Android.Runtime;
using Avalonia.Android;

namespace AgentGrid.Android;

/// <summary>Bootstraps the native Android application and protected phone storage.</summary>
[Application]
public sealed class AndroidApplication : AvaloniaAndroidApplication<MobileApplication>
{
    /// <summary>Initializes a new instance of the <see cref="AndroidApplication"/> class.</summary>
    /// <param name="handle">The JNI reference.</param>
    /// <param name="ownership">The reference ownership.</param>
    public AndroidApplication(nint handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    /// <inheritdoc />
    public override void OnCreate()
    {
        var folder = NoBackupFilesDir?.AbsolutePath ?? throw new InvalidOperationException("Private storage unavailable.");
        PhoneRuntime.Configure(folder, AndroidStorageKey.Load(folder), MainActivity.EnableAlerts);
        MainActivity.RegisterScanner();
        base.OnCreate();
        AndroidPush.Restore(this);
    }
}
