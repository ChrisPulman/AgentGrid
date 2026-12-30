# AgentGrid for iOS

The separate `mobile/AgentGrid.iOS/AgentGrid.iOS.csproj` hosts the shared native Avalonia phone view on .NET 11. It is deliberately outside the desktop solution. Pair the phone with an authenticated HTTPS AgentGrid endpoint before registering push delivery. No custom URL scheme or inbound web link handler is installed.

## Apple setup and signing

Install the .NET 11 iOS workload and the matching supported Xcode on a Mac. Windows requires a paired Mac build host for a runnable signed app; an installed Windows workload alone does not validate native execution. See [Avalonia iOS deployment](https://docs.avaloniaui.net/docs/deployment/ios).

Register the explicit bundle identifier `com.chrispulman.agentgrid` (or override `ApplicationId` with your owned identifier), enable **Push Notifications** for that App ID, and regenerate the development and distribution provisioning profiles. Install the corresponding certificates and profiles on the build Mac. Set `CodesignKey` and `CodesignProvision` through your build environment; do not commit credentials. Debug uses `Entitlements.plist` with development APNs, while Release uses `Entitlements.Release.plist` with production APNs. An ad hoc development build must explicitly choose the entitlement matching its provisioning profile.

```powershell
dotnet build mobile/AgentGrid.iOS/AgentGrid.iOS.csproj -c Debug -r iossimulator-arm64
dotnet publish mobile/AgentGrid.iOS/AgentGrid.iOS.csproj -c Release -r ios-arm64 -p:ArchiveOnBuild=true -p:CodesignKey="Apple Distribution: Your Name (TEAMID)" -p:CodesignProvision="Your Distribution Profile"
```

Use `iossimulator-x64` for an Intel Mac. Before distribution, supply your owned AppIcon asset catalog and reference it through `XSAppIconAssets` in Info.plist, complete App Store metadata and privacy disclosures, and verify the application display/build versions. The source shell intentionally contains no third-party branding or signing assets.

## Push delivery and privacy

The **Device settings → Enable alerts** action requests native notification authorization. Only after permission is granted does the app call APNs registration and submit the returned lowercase hexadecimal token to the paired AgentGrid endpoint. The app saves opt-in with the encrypted pairing and refreshes APNs registration on later launches if iOS still permits notifications. A new pairing requires a new opt-in. Enable alerts again after upgrading from a version without pairing-specific consent. Retry the action after correcting permission, connectivity, or provisioning errors. Follow [Apple's APNs registration guidance](https://developer.apple.com/documentation/usernotifications/registering-your-app-with-apns).

Your trusted push sender must use the app's bundle ID as `apns-topic`, the APNs environment matching the signed app, and alert push type. Send only generic text such as `AgentGrid task needs attention`, with `aps.category` set to `AGENTGRID_TASK`, plus the Master’s 12-character hexadecimal pairing ID in `deviceId` and a nonempty hyphenated task GUID in `taskId`. Both strings belong outside `aps`. Never include prompts, task output, credentials, or private project names: iOS can show the sender's alert on the lock screen before application code runs. Keep the APNs signing key on your server. Do not ship it in the app.

Foreground delivery suppresses banners, sounds, and badges; it never navigates automatically. Only a default user tap on an APNs remote notification carrying the expected category and valid pairing and task identifiers is forwarded to the authenticated shared task view. Local notifications, dismissals, custom actions, and arbitrary external URLs do not open tasks. The notification payload is a navigation hint, never authorization; the paired endpoint must authorize the task again.

## Private local storage and device checks

The app creates a random 32-byte encryption key once, retaining it in its private generic-password Keychain item with synchronization disabled and `WhenUnlockedThisDeviceOnly` protection. No shared Keychain access group is requested. See [Apple's device-only Keychain protection](https://developer.apple.com/documentation/security/ksecattraccessiblewhenunlockedthisdeviceonly). Key access failures stop initialization rather than replacing a key and silently losing access to stored secrets. Restoring encrypted app data to another device requires pairing again; Keychain retention across uninstall may depend on OS behavior.

On a provisioned iPhone, verify first-run pairing, permission denial and retry, fresh APNs token registration, generic lock-screen previews, foreground suppression, background and terminated-app taps, malformed payload rejection, relaunch with retained pairing, endpoint authorization and revocation, and VoiceOver/large text. Neither simulator compilation nor Windows managed compilation proves these device behaviors. No background execution or silent-push capability is requested.
