# Send editor selections to AgentGrid

The VS Code extension and JetBrains plugin send a reviewed selection to a new task or an existing conversation. Both require an exact local project folder, project identity and host identity. They use the normal AgentGrid task pipeline and approval rules.

## Enable the local bridge

Add the local project folder to AgentGrid first. Keep AgentGrid and the editor on the same computer and user account. Git must be available. Remote editor sessions, containers, WSL path translation and untitled files are outside this initial integration.

The bridge is off by default. Exit AgentGrid completely, including its tray process. Generate a fresh secret in a shell and start the AgentGrid desktop executable from that shell. Keep the secret out of project settings, source files and command history. This PowerShell example creates a secret without embedding it in the command text.

```powershell
$editorSecret = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$editorSecret | Set-Clipboard
$env:AGENTGRID_EDITOR_TOKEN = $editorSecret
$env:AGENTGRID_EDITOR_PORT = '42871'
Start-Process -FilePath 'path/to/AgentGrid.exe'
Remove-Item Env:AGENTGRID_EDITOR_TOKEN, Env:AGENTGRID_EDITOR_PORT
$editorSecret = $null
```

Paste the clipboard into the editor token prompt, then clear it with `Set-Clipboard -Value ''`. Avoid clipboard history or synchronization for this secret. The environment variable must contain at least 32 characters. AgentGrid consumes and clears the token and port at its first entry point, before starting any node, watcher, agent or Git child process. The bridge must be explicitly enabled again after a desktop process restart, including an update restart.

Only IPv4 loopback is supported. The listener never accepts browser origins, remote addresses or unauthenticated requests. There is no discovery broadcast, automatic startup setting or remote tunnel. A token grants access to local project names, task titles and context submission, so share it only with the editor you trust.

Remove the environment variable and restart AgentGrid to disable the bridge. Restart with a fresh secret to revoke editor access. Do not run the desktop as administrator to enable the bridge.

On Windows, an HTTP reservation policy can prevent a normal user from starting the listener. An administrator can reserve only `http://127.0.0.1:42871/` for your user account. Keep the reservation limited to that exact prefix. Remove it when no longer needed. Another application owning the port also prevents startup. AgentGrid reports the startup failure in its normal error area.

## Build and use VS Code

The extension uses VS Code 1.95 or later and has no runtime package dependencies. From `integrations/vscode`, use Node.js 22 or later and the verified VS Code extension packaging tool version.

```shell
node --check extension.js
npx @vscode/vsce@4.1.1 package --no-dependencies --allow-missing-repository
```

The output is `agentgrid-editor-0.1.0.vsix`. Review that package before installing it with VS Code's **Extensions Install from VSIX** command. Nothing in the repository installs into a live editor automatically.

Open a trusted local workspace folder that matches an AgentGrid local project folder. Select text in a saved file and run **AgentGrid Send Selection** from the command palette. Enter the token when prompted. It is held in VS Code SecretStorage. The machine-level `agentgrid.port` setting must match the desktop bridge port.

Choose the project and local host, then a new or existing task. Enter the instruction and read the exact plain text preview. The confirmation names the target project, host and task. Cancel leaves the task unchanged. A document edit or trust change before confirmation requires a fresh preview.

Progress appears in a cancellable notification. Cancelling only stops following progress. The grid task continues with its existing approvals. Run **AgentGrid Open Changed File** to choose a current working tree file and jump to its first changed line. New files start at line one. **AgentGrid Set Local Bridge Token** replaces the stored secret.

## Build and use JetBrains

The plugin targets IntelliJ Platform 2024.3, build family 243. This includes compatible JetBrains IDE editions with the platform module. Other build families need a plugin compatibility verification before widening the version range.

Use JDK 21 and Gradle 9.2.1. From `integrations/jetbrains`, run the following commands. Gradle downloads the pinned IntelliJ SDK and build dependencies into its build cache. The build uses IntelliJ Platform Gradle Plugin 2.20.1, whose [documented minimum Gradle version is 9.0](https://plugins.jetbrains.com/docs/intellij/tools-intellij-platform-gradle-plugin.html).

```shell
gradle --no-daemon buildPlugin
gradle --no-daemon verifyPluginStructure
```

The output is `build/distributions/agentgrid-editor-0.1.0.zip`. Review it before using the IDE's **Plugins Install Plugin from Disk** action. A sandbox may be launched with `gradle runIde` for manual checks. Do not point a sandbox at your live IDE configuration or a private project.

In a trusted local project, select text and use **Tools AgentGrid Send Selection** or find that action through **Find Action**. Enter the bridge token and port. The token stays in memory until the IDE closes and is discarded after authentication failure. Choose the exact project and host, choose the task, and inspect the read-only preview before pressing **Send**.

The background task displays streamed progress. Cancel stops following the task and leaves it running in AgentGrid. When work finishes, choose a current working tree file to navigate to its first changed line. Closing the chooser leaves files untouched.

## Context and recovery

Only the selected text and a project-relative file reference are included in the prompt. Unselected buffer contents are not sent. Unsaved selections are labelled as snapshots and do not save or overwrite the buffer. The backing file must already exist as UTF8 text inside the matched Git project. Save untitled and new buffers before selecting them.

The bridge checks Git ignore rules even for tracked files. Ignored files, binary files, files larger than 256 KiB and symbolic or reparse links are rejected. A selection is limited to 131072 characters and an instruction to 16384 characters. The editor reference is an immutable snapshot rather than a live file attachment.

An existing AgentGrid composer draft blocks submission so it cannot be replaced. Send or clear that draft and preview again. A project or host mismatch requires opening the exact local root in both applications and refreshing the editor action. No repository-name guessing or automatic host substitution occurs.

After a timeout, lost response or IDE disconnect, inspect AgentGrid before retrying. The task may already have started. Progress reconnects every twenty frames without resubmitting context. If a task or mapping has been removed, follow it from the desktop instead. There is no automatic context resubmission.

The changed-file list describes the current local working tree, including edits that existed before the task. It does not claim that the agent caused every listed change. Ignored, linked, deleted and unavailable files are omitted. Remote host edits must reach the local working tree through the normal project workflow before local editor navigation can show them.

## Platforms and accessibility

Windows paths are matched without case sensitivity. Linux and macOS paths are matched with case sensitivity to avoid accidental identity substitution. On macOS, use this shell example and paste the clipboard into the editor token prompt. Finder launches do not inherit shell variables.

```shell
editor_token="$(openssl rand -base64 32)"
printf '%s' "$editor_token" | pbcopy
AGENTGRID_EDITOR_TOKEN="$editor_token" AGENTGRID_EDITOR_PORT=42871 /Applications/AgentGrid.app/Contents/MacOS/AgentGrid &
unset editor_token
```

On Linux with Wayland, use the same flow with `wl-copy` and the path to the local executable. On X11, replace `wl-copy` with `xclip -selection clipboard`. These clipboard tools must already be installed. Paste the token into the editor and clear the clipboard afterward. Linux uses the same loopback port and token flow without a Windows HTTP reservation.

```shell
editor_token="$(openssl rand -base64 32)"
printf '%s' "$editor_token" | wl-copy
AGENTGRID_EDITOR_TOKEN="$editor_token" AGENTGRID_EDITOR_PORT=42871 /path/to/AgentGrid &
unset editor_token
```

VS Code uses its native command palette, labelled input boxes, quick picks, editor preview and notifications. JetBrains uses labelled native controls and dialogs with an accessible preview name. Both inherit editor light and dark themes. Use Tab and Shift+Tab to move between controls, arrow keys for choices, Enter to accept and Escape to cancel. Preview text supports keyboard selection and screen-reader reading.

The focused TUnit suite exercises real loopback HTTP success and failure paths, local project and host matching, ignored paths, existing drafts, unsaved snapshots, continued tasks and changed-line navigation. The AgentGrid receiving view is rendered in light and dark themes with a headless keyboard event. The images below show the receiving application.

Maintainers can reproduce focused coverage from the repository root with the following command. The checked-in coverage scope targets editor service methods and avoids unrelated generated view method names that cannot be written as XML by the coverage exporter.

```shell
dotnet test --project tests/AgentGrid.Tests -c Release --treenode-filter '/*/*/EditorBridgeTests/*' --coverage --coverage-settings .config/editor-coverage.xml --coverage-output-format cobertura
```

![Editor context task in AgentGrid light theme](images/issue-9-task-light.png)

![Editor context task in AgentGrid dark theme](images/issue-9-task-dark.png)

Native editor keyboard and screen-reader checks on Windows, Linux and macOS remain a manual platform verification. Packaging checks do not establish those interactive results.

JetBrains trust handling follows the [IntelliJ trusted project guidance](https://plugins.jetbrains.com/docs/intellij/trusted-projects.html). The integration never changes the project's trust setting.
