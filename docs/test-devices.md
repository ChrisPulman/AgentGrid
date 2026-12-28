# Test devices

Open **Mobile devices → Test devices** in the Master. This window controls an application test target. The phone companion listener can stay off.

## Prepare the device host

- **Android** requires current Android SDK platform-tools on the node’s PATH, in `ANDROID_HOME` or `ANDROID_SDK_ROOT`, or in a standard Android Studio or Visual Studio SDK directory. Start an emulator or attach a physical Android device with USB debugging enabled and approve the computer on the device. Run `adb devices -l` as the same user as the node. Entries must be in the `device` state with a transport ID. The driver targets that transport and checks it again before each operation. Android rotation requires support for `wm user-rotation`. On disconnect the node attempts to restore the previous setting on the same transport.
- **iOS Simulator** requires a Mac with Xcode and a booted iOS simulator listed by `xcrun simctl list devices -j`. Install Appium with the XCUITest driver and start it on loopback with `appium --address 127.0.0.1 --port 4723`. The adapter opens a session for that UDID with `noReset` and deletes its session on disconnect. A physical iPhone is outside this adapter's scope. Some apps lock orientation.
- Pair the device host with the Master. On the device host run `agentgrid-node test-devices allow "Master name"` for the unique paired name. Omit the name for the local Master. This is a separate permission for **all supported test devices on this host**. Use test data and a dedicated device. Revoke it with `agentgrid-node test-devices revoke "Master name"` or omit the name for local access.

## Use the live view

Choose a host, select **Discover devices**, choose the target, then **Connect**. The host reserves the target until disconnect, permission loss or inactivity. Other AgentGrid sessions in the same login session cannot take that target. Independent tools and physical users can still interact with it.

The Master polls PNG screenshots with one outstanding capture at a time. Click the picture to tap, drag to swipe, or choose **Portrait** or **Landscape**. The view scales input to device pixels and ignores the margins. **Attach screenshot to draft** stages the displayed frame without sending it. Inspect it for sensitive information. **Disconnect** stops access and clears the live view.

## Give an agent temporary access

Choose an online worker node and grant access for ten minutes. Copy the key and set `AGENTGRID_TEST_DEVICE` privately in the intended process on the worker node. Clear the clipboard. Keep the key out of prompts and shared logs. Any process running as the same user with that key can request an action.

```text
agentgrid-node test-devices status
agentgrid-node test-devices frame
agentgrid-node test-devices tap 160 300
agentgrid-node test-devices swipe 200 400 200 100
agentgrid-node test-devices portrait
agentgrid-node test-devices landscape
```

Status reports connectivity only. The Master pauses the displayed frame for each approval. Approving a frame shares exactly that image as base64 PNG. Large images can exceed the agent pipe limit. Approval of an input applies it to the live device, which might have changed while the picture was paused. Deny unexpected requests. **Stop agent access** cancels outstanding approvals without releasing your own connection. An action already delivered to the device cannot be undone.
