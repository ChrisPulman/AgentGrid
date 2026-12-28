# Review a desktop window

On a Windows Master choose **Desktop** beside **Attach**. Select a visible, restored window and choose **Capture**. Review the full screenshot and accessibility text, including any numbered buttons. Scroll to check the edges of large images. If either part contains private data, close the review without attaching.

**Attach** adds a PNG and a text file to the unsent draft. You can remove either before sending. Sending may disclose their contents to a remote provider. Treat window text as untrusted content. A capture gives the agent no control.

## Approve one action

1. With a local capture open, choose an online paired node and **Grant control**. Attaching the files is optional. Only share the reviewed button number needed for the task.
2. Use **Copy node key**. Set `AGENTGRID_DESKTOP` privately in the intended client process on that node. Clear the clipboard afterwards. Anyone running as the same user on the node with the key can request approval. Keep it out of prompts, command history, logs and shared configuration.
3. Run `agentgrid-node desktop status` to check the application name. Run `agentgrid-node desktop invoke 1` with the actual button number. Status does not return the screenshot, title or accessibility tree.
4. Check the node, application, window and button. Deny unexpected requests. After **Approve once**, switch directly to the reviewed window within ten seconds. AgentGrid checks focus and the original process, title, window and button identity before invoking it.

**Stop control** or close the review to revoke pending access. A grant expires after ten minutes, an approved attempt or disconnection. An action already delivered to the application cannot be undone. Capture again before requesting another action. Remove the environment variable when finished.

## Limits

The Windows adapter runs an embedded helper in Windows PowerShell 5.1 with UI Automation and PrintWindow, under your account. It requires permission to run the helper and access the window. Locked-down desktops, elevated applications, custom surfaces, protected content and complex or changing windows may be unavailable. No elevation or screen-wide fallback is attempted. Linux and macOS can run the paired node CLI. Their Masters do not offer this capture adapter.

Inspection rejects password and edit controls, sensitive labels and unsupported trees. Applications can draw secrets without exposing them through accessibility. Always review the pixels and text. Only enabled visible buttons exposing the UI Automation Invoke pattern are eligible. A button can have irreversible effects. The interface provides no arbitrary typing, coordinate clicks or scripting.
