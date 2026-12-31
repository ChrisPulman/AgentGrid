# Mobile companions

The Android and iOS clients connect to a running Master over a reachable private IPv4 network. They do not need a node token. [Install the signed Android APK](mobile-android.md) from GitHub Releases. The [iOS companion](mobile-ios.md) currently requires a separate signed build on a Mac.

## Pair a phone

Connect the phone and Master either to the same trusted private LAN or to the same Tailscale network. For Tailscale, sign in on both devices. On Android, tap **Get Tailscale on Google Play** on the pairing screen or [install Tailscale](https://play.google.com/store/apps/details?id=com.tailscale.ipn). Select the Master's Tailscale IPv4 address as the interface when using that route. The phone and Master do not need to be on the same Wi-Fi when both can reach each other through Tailscale.

1. On the Master, open **Settings → General → Connections → Mobile devices**. Choose a private IPv4 interface reachable by the phone and an available TCP port. `127.0.0.1` is local to the Master, so a real phone cannot reach it. If the listener is running on that address or another unreachable interface, cancel any active ticket, select **Stop listener**, and choose the reachable interface. Keep the port private.
2. Select **Enable listener**. The Master saves the address for the next startup. Create a fresh ticket after changing the interface. Every paired device can see titles, status, pending questions and answers for current and retained tasks. Check which projects are open before sharing.
3. Grant only the additional capabilities the device needs. **Steer tasks and queue follow-ups** lets this phone send messages immediately or defer them. Changed files and diffs, answering requests and push alerts each have their own switch.
4. Select **Create pairing ticket**, then the eye button to show the one-time QR code in private.
5. In the phone app, choose **Scan QR code** and allow camera access. Check the displayed address against the Master. Choose a recognizable device name and tap **Pair this device**. You can also paste the full ticket if you do not want to use the camera.
6. Once a device pairs, the Master clears the code and refuses any further use of that invitation, including a copy of its text. Scanning alone does not use up the code. The ticket pins the Master certificate and expires after ten minutes. Generating another ticket, cancelling, closing the dialog or stopping the listener invalidates the previous invitation.

The app reads camera frames locally. QR scanning needs a camera on iOS or Android 9 and later. Android 8 supports pasting tickets. Never share a screenshot of an unused code.

## Switch Masters

Tap **Master** at the top of the phone screen, choose **Add Master** and repeat pairing on the other computer. Each Master grants its own permissions. Select a saved address to show its tasks and control it. The phone remembers the selected Master on restart.

On the phone, open **Device settings → Device access** to check permissions for the selected Master. After a refresh the phone hides actions the Master has disabled. You can still read pending questions even when you must answer on the Master. Older Masters may omit permission details. Check **Mobile devices → Paired devices** on the Master in that case. To change permissions, finish any pending messages, revoke the registration on the Master and pair again.

Only the selected Master refreshes in the foreground. Cached answers, queued follow-ups and alert consent are stored separately for each registration. Pending messages resume delivery when you select that Master and reconnect. Unsent drafts stay in memory for their original Master and task. **Device settings → Forget this desktop** removes just the selected connection and its local data. Revoke the phone on that Master to withdraw access there.

## Read and reply

Open a task to read the latest answer shared by the Master. The newest text appears just above the follow-up bar. The conversation follows incoming text and adjusts when the keyboard opens. Scroll up to read earlier text without losing your place, then scroll back to the bottom to resume following. Basic Markdown is formatted for reading and links are displayed as text.

- **Send now** (paper plane) steers the active orchestrator. If the task has finished, the Master can start the next turn immediately. A pending approval still needs your decision. If the Master refuses the message or delivery is unconfirmed, the text stays in the editor. Check the task before retrying. The phone never queues a failed live send automatically.
- **Queue follow-up** (clock) saves this message for later, including when offline. The next paper-plane tap still sends immediately.

Update both the phone and Master for live steering. Existing follow-up access covers both actions. An older Master may refuse **Send now**. You can still use the clock to queue explicitly.

Use the file icon at the top right to open **Files and changes**. Tap a file or **View changes** to inspect it. The back arrow returns to your conversation with the unsent draft intact. From the conversation, the back arrow returns to all tasks. **Device settings** on that screen contains notification setup, the outbox and the option to forget the current desktop.

Requests needing your decision appear above the answer. When a long reply puts them out of view, tap **Review** in the header to jump to the questions. This leaves the decision to you. Use the down arrow (**Latest reply**) to return to the bottom and follow new text again.

The foreground view checks for updates every four seconds. File review accepts paths from the current changed-file list. Decisions require a connection and the current question revision. Refresh if someone else has already answered.

## Work offline

Open any task in the cached task list to queue a follow-up, even if its detail has never been loaded on this phone. The phone keeps details for the last task you opened. Other tasks show their cached title and status with a follow-up editor. Reconnect to load answers, requests, files and diffs. Follow-ups retain their original task destination. The Master checks the device's current follow-up permission when they are delivered.

The phone encrypts its cached state and pending messages with a device-protected key. Unsent drafts stay separate for each task until you close the app or lose the pairing. If a local save fails, the editor keeps your text. Once explicitly queued, the message leaves the editor and appears in the outbox until acknowledged. Queued follow-ups retry in order on refresh with the same order ID. A refused message pauses delivery. Check the desktop queue before discarding pending messages or re-entering anything. If the Master stops between accepting an order and confirming it, the saved receipt blocks duplicate delivery. The Master keeps up to 4,096 receipts across devices and refuses additional orders at capacity. Revoking a device removes its receipts.

**Stop listener** disconnects phones and prevents automatic restart. Registered devices retain their grants. Use **Revoke selected device** for a lost phone. Revocation blocks future requests and the client clears cached data when it receives the rejection. If a push registration detects revocation, the phone immediately returns to pairing and clears the displayed task and drafts. If the operating system blocks cache deletion, the app warns you to clear its local data before reopening it. An offline device cannot be remotely wiped. Changing a saved address or certificate requires pairing again.

## Notifications

The Master checks registered phones when it reads task status. A phone registered before that check can receive the next alert. The Master checks permission again before each delivery, so revoking access also stops queued alerts that have yet to be sent.

Configure [push delivery](mobile-push.md) on the Master and grant alerts during pairing. Enable notifications on the phone. The Master watches for questions and task completion while running. Polling may miss brief transitions. Alerts carry opaque device and task IDs and generic text. Tapping an alert opens its task only when its pairing is selected. A private route to the Master is still required for fresh data. A push cannot approve a request.

## Widget preview evaluation

Keep agent-defined home widgets out of the initial release. A future preview could offer an owner-approved count of tasks needing attention, with a tap opening the authenticated inbox. Exclude agent HTML, scripts, titles and actions. Before enabling the preview, verify stale-state expiry, device revocation, lock-screen privacy and platform background refresh budgets on physical devices.

## Pairing controls

In **Mobile devices**, choose permissions before creating a ticket. The ticket actions stay below the scrolling settings. Copy the ticket directly or use the eye button to show the QR code and text in private. Cancel a ticket before changing permissions. Expired, consumed and cancelled tickets are cleared, and a new ticket starts hidden. The status below the actions confirms pairing.
