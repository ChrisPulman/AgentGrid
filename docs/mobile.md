# Mobile companions

The Android and iOS clients connect to a running Master over a reachable private IPv4 network. They do not need a node token. Use the [Android build guide](mobile-android.md) or [iOS build guide](mobile-ios.md) to install a development build. Both use the shared Avalonia phone interface. The desktop solution builds the shared project and its tests. Native packages require separate platform builds.

## Pair a phone

1. Open **Mobile devices** on the Master. Choose the private interface reachable by the phone and an available TCP port. Loopback is for local testing. Keep the port private.
2. Select **Enable listener**. The Master saves the address for the next startup. Every paired device can see titles, status, pending questions and answers for current and retained tasks. Check which projects are open before sharing.
3. Grant only the additional capabilities the device needs. Changed files and diffs, answering requests, follow-ups and push alerts have independent switches.
4. Generate a ticket and privately transfer the whole line to the phone. Paste it, enter a recognizable device name and pair. The ticket pins the Master certificate and expires after ten minutes. A new ticket replaces the old one. Closing the dialog cancels an unused ticket.

Select a task to review its answer. The foreground view checks for updates every four seconds. File review accepts paths from the current changed-file list. Decisions require a connection and the current question revision. Refresh if someone else has already answered.

## Work offline

Open any task in the cached task list to queue a follow-up, even if its detail has never been loaded on this phone. The phone keeps details for the last task you opened. Other tasks show their cached title and status with a follow-up editor. Reconnect to load answers, requests, files and diffs. Follow-ups retain their original task destination. The Master checks the device's current queue permission when they are delivered.

The phone encrypts its cached state and pending messages with a device-protected key. Unsent drafts stay separate for each task until you close the app or lose the pairing. If a local save fails, the editor keeps your text. Once saved, the message leaves the editor and appears in the outbox until acknowledged. Follow-ups retry in order on refresh with the same order ID. A refused message pauses delivery. Check the desktop queue before discarding pending messages or re-entering anything. If the Master stops between accepting an order and confirming it, the saved receipt blocks duplicate delivery. The Master keeps up to 4,096 receipts across devices and refuses additional orders at capacity. Revoking a device removes its receipts.

**Stop listener** disconnects phones and prevents automatic restart. Registered devices retain their grants. Use **Revoke selected device** for a lost phone. Revocation blocks future requests and the client clears cached data when it receives the rejection. If a push registration detects revocation, the phone immediately returns to pairing and clears the displayed task and drafts. If the operating system blocks cache deletion, the app warns you to clear its local data before reopening it. An offline device cannot be remotely wiped. Changing a saved address or certificate requires pairing again.

## Notifications

The Master checks registered phones when it reads task status. A phone registered before that check can receive the next alert. The Master checks permission again before each delivery, so revoking access also stops queued alerts that have yet to be sent.

Configure [push delivery](mobile-push.md) on the Master and grant alerts during pairing. Enable notifications on the phone. The Master watches for questions and task completion while running. Polling may miss brief transitions. Alerts carry opaque device and task IDs and generic text. Tapping an alert opens the matching task on the paired device. A private route to the Master is still required for fresh data. A push cannot approve a request.

## Widget preview evaluation

Keep agent-defined home widgets out of the initial release. A future preview could offer an owner-approved count of tasks needing attention, with a tap opening the authenticated inbox. Exclude agent HTML, scripts, titles and actions. Before enabling the preview, verify stale-state expiry, device revocation, lock-screen privacy and platform background refresh budgets on physical devices.

## Pairing controls

In **Mobile devices**, choose permissions before creating a ticket. The ticket actions stay below the scrolling settings. Copy the ticket directly or use the eye button to show it in private. Cancel a ticket before changing permissions. Expired, consumed and cancelled tickets are cleared, and a new ticket starts hidden. The status below the actions confirms pairing.
