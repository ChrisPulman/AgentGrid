# Direct mobile push

Desktop AgentGrid can send generic task alerts directly to Apple APNs and Firebase HTTP v1. Provider credentials stay on the desktop; paired devices never receive them. Delivery requires owner-provided credentials and native registrations. No credentials or live delivery are required for the fake-HTTP tests.

Open **Settings → General → Connections → Mobile devices** in the Master to inspect Android and iOS setup separately. The Master checks whether the local files exist and whether the Apple identifiers are present and well formed. It shows the Apple sandbox or production environment. It does not display credentials or validate a provider login during this check. In a Master with the new push setup controls, under **Firebase notifications for Android**, choose **Choose service-account JSON**. The Master checks the file locally and applies it to new alerts immediately. **Clear local selection** restores the startup configuration. The environment variables below remain available for provider setup.

For Android, register `com.chrispulman.agentgrid` in Firebase, and use the same project for the phone's client configuration and the Master's service account. The next Android build lets you select `google-services.json` under **Device settings → Notifications** before tapping **Enable alerts**; 0.8.0 needs client options packaged at build time. See [Android FCM setup](mobile-android.md#optional-fcm-setup) for the complete steps. The client file contains non-secret identifiers; the service account JSON is a private server credential and must stay on the Master.

Task alerts carry the 12-character hexadecimal device ID issued during pairing and a separate task GUID. A tap must match the current device registration and a task the paired Master shares. Neither field grants access. If a tap arrives while the phone is loading work, the app opens the latest requested task after the current operation finishes. Switching tasks keeps each unsent follow-up with its original task.

A registration confirms that the phone supplied a destination. After a task transition the Master reports how many attempted notifications the providers accepted. Acceptance does not prove that a phone displayed a notification. The monitor samples every five seconds and queues up to 64 transitions in memory while providers respond. At capacity observation waits for delivery to catch up. Brief changes between samples may be missed. Each send rechecks device permissions and token ownership. Stopping the listener cancels outstanding delivery and discards pending alerts.

When using environment variables, set them before starting AgentGrid.

| Variable | Value |
| --- | --- |
| `AGENTGRID_APNS_KEY_PATH` | Absolute local path to the owner's APNs `.p8` signing key |
| `AGENTGRID_APNS_KEY_ID` | Apple key ID |
| `AGENTGRID_APNS_TEAM_ID` | Apple developer team ID |
| `AGENTGRID_APNS_TOPIC` | Native iOS application bundle ID |
| `AGENTGRID_APNS_SANDBOX` | `true` for development APNs; production otherwise |
| `AGENTGRID_FCM_SERVICE_ACCOUNT_PATH` | Absolute local path to the owner's Google service-account JSON |

Restrict credential files to the desktop user account. Do not commit keys or put them in pairing links, native app settings or logs. Restart AgentGrid after changing environment variables or replacing a credential file in place. Selecting a Firebase file in Mobile devices refreshes the sender immediately. Revoke compromised keys through the provider console and restart the desktop to drop its token cache. Missing configuration disables that platform; malformed credentials or failed delivery return a generic failure.

APNs uses .NET ECDsa P-256 to create ES256 provider tokens, cached for forty minutes. APNs requests require HTTP/2 and include the bundle topic, alert push type and `AGENTGRID_TASK` category. The alert says only “A task needs your attention.” Its custom fields are `deviceId` and `taskId` (GUID D format).

FCM uses .NET RSA to sign the official RS256 OAuth service-account assertion with the `firebase.messaging` scope. Access tokens are exchanged only at `https://oauth2.googleapis.com/token`; any `token_uri` from the credential file is ignored. The validated project ID determines the fixed `https://fcm.googleapis.com/v1/projects/{project}/messages:send` endpoint. The Firebase Cloud Messaging API must be enabled and the service account must have permission to send messages. Android receives a high-priority data-only message containing `deviceId` and `taskId`; the native app displays the same generic alert and performs authenticated task navigation on tap.

There are no arbitrary endpoint overrides or redirects. Requests have a fifteen-second transport timeout and twenty-second overall deadline, including authorization. OAuth responses are limited to 64 KiB. Delivery results report provider acceptance, not device receipt; response bodies, registration tokens, credentials and exception messages are never logged. Push failures do not revoke pairing; native token rotation and explicit device revocation remain part of the paired-device registry. There is no automatic retry loop.

Provider references: [Apple token-based APNs authentication](https://developer.apple.com/documentation/usernotifications/establishing-a-token-based-connection-to-apns), [Apple notification requests](https://developer.apple.com/documentation/usernotifications/sending-notification-requests-to-apns), [Firebase HTTP v1 authorization](https://firebase.google.com/docs/cloud-messaging/send/v1-api), and [Google service-account OAuth assertions](https://developers.google.com/identity/protocols/oauth2/service-account).
