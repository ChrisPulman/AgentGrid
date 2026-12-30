# AgentGrid 0.8.0

Start with [the upgrade checklist](updates.md). The Master and nodes still use protocol 5. Update every participating host before relying on device targeting or time limits. A 0.7.0 node can connect but does not enforce the new start deadline after work has waited in its queue.

## Take a change from a repository to a device

```mermaid
flowchart TD
    A[Sign in on the Master] --> B[Find a repository and clone it]
    B --> C[Choose the task, accounts and permissions]
    C --> D{Can the worker see the change?}
    D -->|Only in a local checkout| E[Use a connected node]
    D -->|Pushed to GitHub| F[Use an eligible cloud job or connected node]
    E --> G[Review the diff and run tests]
    F --> G
    G --> H{Needs a test device?}
    H -->|Yes| I[Approve the device and a provider on its host]
    H -->|No| J[Review the pull request and checks]
    I --> J
```

1. **Open a project.** Use **Project → Open → GitHub and Azure DevOps**. Sign in with `gh` or `az` on the Master. For Azure DevOps, either `https://dev.azure.com/example/` or `https://example.visualstudio.com/` identifies the organization. Check the destination before cloning. For an existing checkout, open **Repository workspace**.
2. **Write the task.** Type **@** at a word boundary to add a file, folder, goal, plan or tool. Filter by typing, navigate with the arrow keys and press **Enter**. The [prompt editor](draft-workflow.md) formats Markdown inline. Paste a web address over selected words to create a link. **Suggest title** asks the active orchestrator once. Edit its suggestion, accept it or leave the original title alone.
3. **Pick the environment.** Grid shows enabled nodes and their platforms. A cloud job sees the pushed GitHub revision. To keep unpublished changes private, use a connected node with the workspace. Choose **More options → Test devices** and select an Android device, an iOS simulator or **Auto**. Approve access for the provider on the device host. A cloud job cannot drive a local emulator.
4. **Review the result.** Use [Git review](git-review.md) to inspect the diff. For a pull request, choose **Manage repository → Pull requests → View details and review**. The browser can have a different signed-in account from the CLI. Check both before submitting. **Review change** shows the target and proposed API operation before confirmation.

The [repository workspace](repository-workspace.md) also covers issues or work items, wikis, discussions, coding agents, Actions or Pipelines, and runners or agents. Available actions depend on the service, account and permissions. The provider page handles operations outside the native forms.

## Give the right node enough time

| Decision | What to configure |
| --- | --- |
| Which account can help? | Create [lightweight account profiles](agents.md#lightweight-account-profiles) for Codex or Claude under **Settings → This computer**. Verify each sign-in and enable eligible backups before starting. Profiles share the operating system account and its permissions. Use separate worktrees for concurrent edits. |
| When can the node work? | In **Settings → Nodes**, set [weekly availability](remote-nodes.md#set-weekly-availability). Allow for setup, testing, cleanup and the handoff minute. A 20-minute step cannot start at 06:45 in a window ending at 07:00. Running actions can finish. |
| Which model should it use? | Set **Lower-cost alternative** for a worker. You decide which model costs less. The orchestrator can request it for routine delegated work. Otherwise the normal selection applies. The orchestrator keeps its own model. |
| How many accounts can run together? | Set host limits under **Settings → Computers**. All the accounts on a computer share its CPU and memory. Follow the activity cards to see the actual assignment. Expand a [native subagent](native-subagents.md) for details. |
| Can the host run unattended? | Choose [headless Windows service mode](agents.md#unattended-windows-nodes) for work that needs no interactive desktop. Administrator rights are a separate choice. Firewall rules still apply to applications started by a task. |

## Write, speak and review

Choose **More options → Audio**. The input selector applies to subsequent recordings until the Master restarts. Start and stop recording, or import a compatible WAV. Play the clip and stop playback at any time without losing the transcript. Transcribe locally with [Whisper and a local model](dictation.md) or type the words. Inserting text keeps selected words and places new text after them. Attaching the recording is a separate choice where supported.

![Audio review with the microphone selector, playback and editable transcript](images/voice-review-080.png)

Capture and playback use bundled SDL3. HyperCodecs converts the microphone stream to mono 16 kHz PCM16. Recording and playback work without separate audio executables. **Ctrl+Shift+D** opens prompt dictation. Read the notice, start recording and use **Esc** to discard. Review any remote transcription destination before sending audio.

## Control what leaves the host

- **Publication.** [Git identity checks](git-review.md#commit-and-pull-request-identity) verify the account on the publishing host and check outgoing history for extra attribution. A sign-off must match the verified identity. Missing verification blocks managed publication. External cloud jobs or unrestricted shell commands can operate outside these checks.
- **Desktop and browser testing.** The Master includes a restricted [Computer Use and Browser Use helper](desktop-context.md). Review the target and proposed operation. Use test data in visible Windows apps and local browser pages. The repository review browser stays under user control.
- **Devices.** The [device view](test-devices.md) fits the available space and explains rotation locks. Try a rotatable app when the launcher stays in portrait. A physical iPhone is outside the simulator adapter.
- **Connections.** Open **Settings → General → Connections** for mobile devices, remote nodes, assistant access and [Teams](teams.md). Pair a trusted device with a one-use ticket. Check a Teams grant before confirming edits. A plugin shows its requested permissions in a [separate review step](application-plugins.md).
- **Setup and recovery.** Use **Setup help** for local guidance. **Ask agent for steps** sends the displayed setup tip to the indicated agent and may use provider quota. Check the [diagnostics guide](diagnostics.md) when a local node fails to start. Review the cause before resetting settings.

## Install and verify

Download the complete archive or installer for your platform. The [signed Android APK](mobile-android.md) now appears in the same checksum list as the desktop files. The [iOS companion](mobile-ios.md) still requires your own Apple signing setup.

The release also updates the Android Gson dependency, checks PDF rendering in Chromium and Edge, waits for iOS simulator rotation before capturing screenshots, verifies the selected theme in visual tests and keeps generated Avalonia names valid in XML coverage reports.
