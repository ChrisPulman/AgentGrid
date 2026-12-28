# Android companion

`mobile/AgentGrid.Android/AgentGrid.Android.csproj` is the native Avalonia 12 Android
head for `AgentGrid.Mobile`. It targets .NET 11 / Android API 37, supports Android
8.0 and newer, and stays outside the desktop solution. Install the .NET Android
workload, Android SDK platform 37, and JDK 21 before building:

```powershell
dotnet build mobile/AgentGrid.Android/AgentGrid.Android.csproj
```

The app works without Firebase configuration. Connect and pair using the shared
phone UI. The shared runtime is configured before Avalonia initializes, with a
random 32-byte storage key. The key is encrypted with an Android Keystore AES-256
GCM key; only its nonce and ciphertext are stored in the app's no-backup folder.
Backup is disabled. A corrupt envelope or inaccessible Keystore key fails closed;
it never silently replaces a key needed to decrypt existing pairing credentials.
Clearing app data removes pairing and requires pairing again.

## Optional FCM setup

The project uses Microsoft's official `Xamarin.Firebase.Messaging` .NET Android
binding, centrally pinned to `125.1.3`. See the [binding package](https://www.nuget.org/packages/Xamarin.Firebase.Messaging/125.1.3)
and [Firebase Android setup](https://firebase.google.com/docs/cloud-messaging/android/client).

After explicit permission the Android client calls Firebase registration and receives a Firebase installation ID through `OnRegistered`. The Master sends these destinations through the HTTP v1 `fid` field and keeps `token` for existing registrations from older Android clients. Upgrade the Master before enabling alerts on the new Android client. See [Firebase’s migration guide](https://firebase.google.com/docs/cloud-messaging/migrate/tokens-to-fids).

For an app registered as `com.chrispulman.agentgrid`, create the ignored file
`mobile/AgentGrid.Android/firebase-options.local.json` before building:

```json
{
  "applicationId": "YOUR_FIREBASE_MOBILE_APP_ID",
  "apiKey": "YOUR_FIREBASE_ANDROID_API_KEY",
  "projectId": "YOUR_FIREBASE_PROJECT_ID",
  "senderId": "YOUR_FIREBASE_PROJECT_NUMBER"
}
```

These are client app configuration values, shipped inside the APK. Never place a
service account or FCM sending credential in this file or the app. Restrict the
client API key for your app in Google Cloud. No configuration or sending
credentials are committed. The file is conditionally bundled as an Android asset;
Firebase is initialized explicitly from its values.

Firebase auto-init, default data collection, and analytics collection default to
disabled. Tap **Enable alerts** in the phone UI to opt in. Android 13+ requests
`POST_NOTIFICATIONS` at that point; denial leaves the app usable. After permission
is granted, the app persists alert opt-in and obtains the current FCM token.
`OnNewToken` registers subsequent rotations through `PhoneRuntime.RegisterPush`;
startup also refreshes the current token, allowing a retry after pairing or a
registration failure. Errors expose only a generic safe message. Enable alerts
again to retry; Android Settings controls notification revocation.

## Payload and tap boundary

Send **data-only**, high-priority FCM messages containing opaque string `deviceId` and `taskId`
fields. Do not use the FCM `notification` object: Android can render that object
in the background before application code runs. The receiving service ignores
notification-bearing messages when invoked. Send no task text, secrets, commands,
or message previews. The app always renders the fixed text “A task needs your
attention.” with secret lock-screen visibility.

Receipt never opens or executes a task. Only a user tap on an app-generated
immutable, one-shot pending intent reaches the unexported notification activity.
The exported launcher accepts no task extras or external deep links. The tap
passes only the bounded device/task identifiers to shared authenticated task
loading; the payload is a navigation hint, never authorization or task content.

## Device verification

On an emulator with Google APIs or a physical Google Play device, verify missing
configuration startup, pairing and reconnect, permission denial/grant/revocation,
initial token registration and token rotation, process-death notification taps,
foreground/background data-only delivery, and generic locked-screen content.
Verify that an external intent to the launcher cannot open an arbitrary task and
that reinstall or clearing data requires new pairing. Push delivery needs real
Firebase configuration and sending infrastructure and is not verified by an APK
build. Release signing and store distribution use separately provisioned secrets.

Avalonia's Android application/activity initialization follows the
[Avalonia 12 migration guidance](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes).
