# Test devices

Open **Mobile devices → Test devices** in the Master. This window controls an application test target. The phone companion listener can stay off.

## Prepare the device host

- **Android** requires current Android SDK platform-tools on the node’s PATH, in `ANDROID_HOME` or `ANDROID_SDK_ROOT`, or in a standard Android Studio or Visual Studio SDK directory. Start an emulator or attach a physical Android device with USB debugging enabled and approve the computer on the device. Run `adb devices -l` as the same user as the node. Entries must be in the `device` state with a transport ID. The driver targets that transport and checks it again before each operation. Android rotation requires support for `wm user-rotation`. On disconnect the node attempts to restore the previous setting on the same transport.
- **iOS Simulator** requires a Mac with Xcode and a booted iOS simulator listed by `xcrun simctl list devices -j`. Install Appium with the XCUITest driver and start it on loopback with `appium --address 127.0.0.1 --port 4723`. The adapter opens a session for that UDID with `noReset` and deletes its session on disconnect. The first connection can take several minutes while Xcode builds WebDriverAgent. The node allows up to seven minutes for discovery and setup, then applies its normal two-minute inactivity limit. A physical iPhone is outside this adapter's scope. Some apps lock orientation.
- Pair the device host with the Master. On the device host run `agentgrid-node test-devices allow "Master name"` for the unique paired name. Omit the name for the local Master. This is a separate permission for **all supported test devices on this host**. Use test data and a dedicated device. Revoke it with `agentgrid-node test-devices revoke "Master name"` or omit the name for local access.

## Select a device for a task

Open an active task before opening **Test devices**. Its title appears above the host picker. **Configure devices** opens tools on the Master. **Android device manager** opens Android Studio or, on Windows, Visual Studio's Android Device Manager. On macOS, **iOS Simulator** opens Simulator. Create or edit a virtual device in the platform tool and boot it. For a remote host, use the tools there. Return to AgentGrid and choose **Discover devices** to refresh the running inventory.

Select a device yourself or select **Auto** when the host has several devices. Auto sends the task description and numbered platform and model names to the task's orchestrator in a separate read-only request. It may use provider credits. Review or change the suggestion before connecting. If the provider cannot make a choice, the previous selection stays in place.

After connecting, open the settings icon in the device toolbar and choose **Use for this task**. This sends the device identifier and short host reference to the orchestrator as a task message. The current draft, question responses and access permissions stay unchanged. When you reopen the window and rediscover devices, the Master restores the last confirmed choice for that run if it is still available. Closing the window releases the lease. Reopen Test devices after switching tasks or orchestrators. You can also use the viewer without a task.

## Use the live view

Choose a host, select **Discover devices**, choose the target, then **Connect**. The host reserves the target until disconnect, permission loss or inactivity. Closing the connection during startup cancels the pending driver request and releases the reservation when the driver exits. Other AgentGrid sessions in the same login session cannot take that target. Independent tools and physical users can still interact with it.

The Master polls PNG screenshots with one outstanding capture at a time. Click the picture to tap, drag to swipe, or choose **Portrait** or **Landscape**. The view scales input to device pixels and ignores the margins. **Attach screenshot to draft** stages the displayed frame without sending it. Inspect it for sensitive information. **Disconnect** stops access and clears the live view.

## Work with the live screen

Connecting hides setup and fits the entire frame without stretching or cropping it. The toolbar moves between the left and top edges as the window or device rotates. **F11** toggles full screen. **Escape** restores the previous window. Open **Connection and agent access** to see the selected target or change sharing. A pending approval remains visible when the settings panel is closed.

On Android, press and hold in place for half a second to send a long press. Use **Android back**, **Android home** and **Recent apps** to navigate without a hardware keyboard. Use the device’s on-screen keyboard for text. The image refreshes periodically and is intended for interaction checks, not frame-rate measurements. Use matching updated Master and node builds for Android navigation.

## Local emulator awareness

When a provider starts on the Master’s own node, AgentGrid checks the local ADB server on loopback port 5037 for authorized emulator transports. The provider receives the count and the current host consent state. The check skips cloud jobs, remote nodes, and runs without a verified local Master identity. It omits physical devices, serial numbers and credentials. A running emulator can still be booting or in use. Discovery grants no control.

## Give an agent temporary access

Choose an online worker node and grant access for ten minutes. Copy the key and set `AGENTGRID_TEST_DEVICE` privately in the intended process on the worker node. Clear the clipboard. Keep the key out of prompts and shared logs. Any process running as the same user with that key can request an action.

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

Status reports connectivity only. The Master pauses the displayed frame for each approval. Approving a frame shares exactly that image as base64 PNG. Large images can exceed the agent pipe limit. Approval of an input applies it to the live device, which might have changed while the picture was paused. Deny unexpected requests. **Stop agent access** cancels outstanding approvals without releasing your own connection. An action already delivered to the device cannot be undone.

## Verify a disposable iOS simulator

In the **ci** workflow, select **Run workflow** and enable **Exercise a disposable iOS simulator with Appium on macOS**. The existing Mac job installs Appium and XCUITest in a temporary directory, creates an iPad simulator using an installed Xcode runtime, installs a dedicated touch test app and starts Appium on loopback. The Master connects through an isolated paired node. The check verifies tap and upward swipe receipts written by the app, waits for fresh portrait frames, then captures landscape after the app confirms rotation has finished. It disconnects after saving both views. The runner deletes the simulator and publishes the two screenshots as the **ios-workspace** artifact. Normal pull request checks leave this option off.
