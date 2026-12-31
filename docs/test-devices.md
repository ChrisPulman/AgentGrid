# Test devices

Open **Mobile devices → Test devices** in the Master. This window controls an application test target. The phone companion listener can stay off.

## Find an emulator on this computer

1. Open **Test devices**. With the local host selected, **Installed on this computer** lists Android virtual devices and, on macOS, available iOS simulators. This includes powered-off profiles. Listing them starts no emulator and grants no device access.
2. If needed, open **Configure devices** and start a profile in Android Device Manager, Android Studio or Simulator. Choose **Discover devices** after creating or starting one.
3. Choose **Allow local device access** if you want this Master to view and control **all supported devices** on this computer. This persists until you disconnect and choose **Revoke local device access**. Agents still need separate approval.
4. Pick a target under **Running devices**. Only running, authorized targets can be connected or assigned to a task.

If a profile is missing, check `emulator -list-avds` under the desktop account or `xcrun simctl list devices available` on macOS. Other Android emulators can appear under **Running devices** if they expose an authorized ADB transport. Their private offline profiles are outside the Android SDK inventory.

## Prepare the device host

- **Android** requires current Android SDK platform-tools on the node’s PATH, in `ANDROID_HOME` or `ANDROID_SDK_ROOT`, or in a standard Android Studio or Visual Studio SDK directory. Start an emulator or attach a physical Android device with USB debugging enabled and approve the computer on the device. Run `adb devices -l` as the same user as the node. Entries must be in the `device` state with a transport ID. The driver targets that transport and checks it again before each operation. Android rotation requires support for `wm user-rotation`. On disconnect the node attempts to restore the previous setting on the same transport.
- **iOS Simulator** requires a Mac with Xcode and a booted iOS simulator listed by `xcrun simctl list devices -j`. Install Appium with the XCUITest driver and start it on loopback with `appium --address 127.0.0.1 --port 4723`. The adapter opens a session for that UDID with `noReset` and deletes its session on disconnect. The first connection can take several minutes while Xcode builds WebDriverAgent. The node allows up to seven minutes for discovery and setup, then applies its normal two-minute inactivity limit. A physical iPhone is outside this adapter's scope. Some apps lock orientation.
- Pair the device host with the Master. On the device host run `agentgrid-node test-devices allow "Master name"` for the unique paired name. Omit the name for the local Master. This is a separate permission for **all supported test devices on this host**. Use test data and a dedicated device. Revoke it with `agentgrid-node test-devices revoke "Master name"` or omit the name for local access.

## Select a device for a task

**Before sending a task**, open **More options → Test devices** in the prompt. Select a paired host and choose **Discover devices**. Pick a running Android emulator or iOS simulator and choose **Use for next task**, or select **Auto** to let the provider choose a suitable virtual device on that host. Check the selection in the prompt before sending. Include a ready local orchestrator or worker on that host in the task. The choice travels with queued work. An explicit target stays fixed for that run, even if it goes offline. Selecting a device does not grant access.

![Test devices showing a Pixel 7 with Use for next task and Auto beside it](images/task-device-draft.png)

When you reopen a queued or running task, the Master restores the selected host and emulator or **Auto** from the orchestrator. If that host is offline, the Master leaves the host picker empty. Once it reconnects, choose **Refresh paired hosts** beside the picker, select the host and discover its devices again. Restoring a selection never restores control permissions.

**During a task**, open **Test devices** from the prompt. The title above the host picker identifies the task. **Configure devices** opens tools on the Master. **Android device manager** opens Android Studio or, on Windows, Visual Studio's Android Device Manager. On macOS, **iOS Simulator** opens Simulator. Create or edit a virtual device in the platform tool and boot it. For a remote host, use the tools there. Return to AgentGrid and choose **Discover devices** to refresh the running inventory.

For a task started without a fixed device, select a device yourself or select **Auto** when the host has several devices. Auto sends the task description and numbered platform and model names to the task's orchestrator in a separate read-only request. It may use provider credits. Review or change the suggestion before connecting. If the provider cannot make a choice, the previous selection stays in place.

After connecting, open the settings icon in the device toolbar and choose **Use for this task**. For an emulator or simulator, the Master asks the leading node to confirm your choice. Only the Master that started the task can do this. Select a host with a local provider assigned to this task. If the task started with **Auto**, you can choose a specific emulator on that host. A fixed selection stays fixed. A physical device remains a manual choice communicated in a task message.

The next provider turn on the selected host receives the emulator choice. Other hosts and cloud providers do not receive its identifier. Running processes keep their existing environment. The choice follows the task through recovery and leader changes. Queued tasks retain their own settings. Update the leading node if it does not support live selection.

Closing the window releases the lease. When you reopen the window, rediscover devices to restore the last available choice. Grant access separately for a new session. Your draft and question responses stay unchanged. You can also use the viewer without a task.

## Use the live view

Choose a host, select **Discover devices**, choose the target, then **Connect**. The host reserves the target until disconnect, permission loss or inactivity. Closing the connection during startup cancels the pending driver request and releases the reservation when the driver exits. Other AgentGrid sessions in the same login session cannot take that target. Independent tools and physical users can still interact with it.

The Master polls PNG screenshots with one outstanding capture at a time. Click the picture to tap, drag to swipe, or choose **Portrait** or **Landscape**. The view scales input to device pixels and ignores the margins. **Attach screenshot to draft** stages the displayed frame without sending it. Inspect it for sensitive information. **Disconnect** stops access and clears the live view.

## Work with the live screen

Connecting hides setup and fits the entire frame without stretching or cropping it. The toolbar moves between the left and top edges as the window or device rotates. **F11** toggles full screen. **Escape** restores the previous window. Open **Connection and agent access** to see the selected target or change sharing. In narrow windows, settings scroll above the live device. Widen the window to move them beside it, or use the same button again to give the device the full preview area. A pending approval remains visible when the settings panel is closed.

On Android, press and hold in place for half a second to send a long press. Use **Android back**, **Android home** and **Recent apps** to navigate without a hardware keyboard. Use the device’s on-screen keyboard for text. The image refreshes periodically and is intended for interaction checks, not frame-rate measurements. Use matching updated Master and node builds for Android navigation.

## Local emulator awareness

At the start of a local provider turn, AgentGrid checks running Android emulators through the local ADB server and booted iOS simulators on macOS. A local Master can see a count before consent. Remote discovery requires approval from the device host. Only approved providers on that host receive the local virtual device IDs. A leader elsewhere can delegate to an eligible worker on the selected host. Cloud jobs receive no automatic device credentials or local inventory. A running emulator can still be booting or in use.

## Give an agent temporary access

**Active task** — Connect the chosen device, open the device toolbar settings and choose **Grant 10-minute access**. Leave the window open. Send a follow-up asking the orchestrator to test the project. A new local provider turn for that task on the selected host receives the temporary session automatically. A running process needs a new turn to pick it up. Review each frame or action and use **Stop agent access** to revoke the session. Never paste a key into the conversation.

**Standalone viewer** — Choose an online worker node and grant access for ten minutes. Copy the key and set `AGENTGRID_TEST_DEVICE` privately in the intended process on the worker node. Clear the clipboard. Keep the key out of prompts and shared logs. Any process running as the same user with that key can request an action.

```text
agentgrid-node test-devices status
agentgrid-node test-devices frame
agentgrid-node test-devices tap 160 300
agentgrid-node test-devices swipe 200 400 200 100
agentgrid-node test-devices portrait
agentgrid-node test-devices landscape
agentgrid-node test-devices back
agentgrid-node test-devices home
agentgrid-node test-devices recents
agentgrid-node test-devices hold 160 300
```

Status reports connectivity only. The Master pauses the displayed frame for each approval. Press **F6** to focus **Deny** without answering, then **Tab** to reach **Allow**. Press **Space** to confirm the focused choice. If the device does not confirm an approved action, inspect the live screen before retrying to avoid sending input twice. Approving a frame shares exactly that image as base64 PNG. Large images can exceed the agent pipe limit. Approval of an input applies it to the live device, which might have changed while the picture was paused. Deny unexpected requests. **Stop agent access** cancels outstanding approvals without releasing your own connection. An action already delivered to the device cannot be undone.

## Check rotation on Android

Open a screen that supports both orientations, such as the Android Settings home screen on a Pixel. Use **Portrait** and **Landscape** in the device toolbar. AgentGrid checks incoming frames after each request. If the display stays unchanged, a brief message explains that the foreground app may lock rotation. AgentGrid respects that lock. The Pixel launcher can stay in portrait even when the device accepts a landscape request.

For live verification, open Android Settings on a disposable emulator and set `AGENTGRID_ROTATION_EMULATOR` to its ADB serial. On a Pixel with a portrait-locked launcher, also set `AGENTGRID_PIXEL_LAUNCHER=1`. Run `TestDevicesViewModelTests.LiveAndroidWorkspace`. It checks both orientations in Settings before returning home to check the lock notice when opted in.

## Verify a disposable iOS simulator

In the **ci** workflow, select **Run workflow** and enable **Exercise a disposable iOS simulator with Appium on macOS**. The existing Mac job installs Appium and XCUITest in a temporary directory, creates an iPad simulator using an installed Xcode runtime, installs a dedicated touch test app and starts Appium on loopback. The Master connects through an isolated paired node. The check verifies tap and upward swipe receipts written by the app, waits for fresh portrait frames, then captures landscape after the app confirms rotation has finished. It disconnects after saving both views. The runner deletes the simulator and publishes the two screenshots as the **ios-workspace** artifact. Normal pull request checks leave this option off.
