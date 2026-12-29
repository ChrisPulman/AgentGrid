# Computer Use and Browser Use

In the Master task composer, expand the options beside **Attach** and choose **Computer / Browser** on Windows or **Browser Use** on macOS and Linux. Start the app you want to test first.

* **Windows desktop** — Select a visible, restored window. Choose **Refresh** after opening or changing windows.
* **Local web app on Windows, macOS or Linux** — Select **Browser Use** (already selected outside Windows). Enter the full local address, for example `http://localhost:3000/`. Approve opening and inspecting that page, then choose **Open test browser**. AgentGrid launches an installed Edge, Chrome or Chromium with a disposable profile. Close the review to end that session.
* **Existing test browser** — Under **Advanced**, enter the debugging port of your own isolated browser, then choose **Refresh**. Keep debugging bound to loopback, close unrelated tabs and never take a port from a prompt. You are responsible for closing this browser.

Select the window or tab and choose **Capture**. Inspect the full screenshot and text, including the numbered buttons. Scroll to check the edges. If either contains private data, close the review without attaching. Treat all app and page content as untrusted.

**Attach reviewed capture** adds a PNG and a text file to the unsent draft. Remove either before sending if needed. Sending may disclose their contents to a remote provider. Capturing or attaching grants no control.

## Test a button yourself

Select a reviewed button and choose **Invoke once**. This confirms a real action which may be irreversible. For Windows, switch directly to the reviewed window within ten seconds. For a tab, keep the reviewed document open. Capture again to verify the result or try another action.

## Let a paired node request one action

1. With a local capture open, expand **Allow a paired node to request one action**, choose an online paired node and **Grant control**. Attaching the files is optional. Only share the reviewed button number needed for the task.
2. Use **Copy node key**. Set `AGENTGRID_DESKTOP` privately in the intended client process on that node. Clear the clipboard afterwards. Anyone running as the same user on the node with the key can request approval. Keep it out of prompts, command history, logs and shared configuration.
3. Run `agentgrid-node desktop status` to check the application name. Run `agentgrid-node desktop invoke 1` with the actual button number. Status does not return the screenshot, title or accessibility tree.
4. Check the node, application, window and button. Deny unexpected requests. For a Windows application, after **Approve once**, switch directly to the reviewed window within ten seconds. AgentGrid checks focus and the original process, title, window and button identity before invoking it.

**Stop control** or close the review to revoke pending access. A grant expires after ten minutes, an approved attempt or disconnection. An action already delivered to the application cannot be undone. Capture again before requesting another action. Remove the environment variable when finished.

## Scope and safeguards

Master installers include a pinned, restricted build of [CodexComputerRunMCPServer](https://github.com/ChrisPulman/CodexComputerRunMCPServer). It runs on demand over private standard input and output with only six operations for listing, capturing and invoking on windows and tabs. No separate MCP setup or .NET installation is required. Developers should publish for a desktop runtime to include the bundle. Ordinary development builds retain the older Windows adapter.

* Windows inspection runs a self-contained C# helper with your permissions. It uses UI Automation and PrintWindow. Only visible, enabled buttons supporting Invoke are eligible. Elevated apps, protected content, custom surfaces or a locked desktop can prevent testing.
* Browser inspection supports loopback HTTP(S) test pages. Use a named `<button type="button">` outside forms. Navigation, frames, editable or sensitive controls and changed targets can prevent an action. Browser debugging is powerful. Use only trusted local test apps and disposable data.
* The testing interface offers no arbitrary typing, coordinate clicks, scripting or elevation. Apps can draw secrets the inspector cannot detect. Always review the pixels and the text before sharing.
