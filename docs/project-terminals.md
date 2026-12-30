# Project terminals

A terminal gives the selected Master **interactive shell access as the node's operating-system user**. The approved directory sets the initial working directory. A shell can change directories, access other files and start processes with that user's permissions. Grant access only to trusted Masters. The agent's task permission level does not constrain a shell.

## Enable a project

Start the node once to initialize its profile. On that computer, as the node owner, run the following with the actual absolute project path.

```sh
agentgrid-node terminal allow --directory /home/me/project
```

For a default Windows installation, use PowerShell on the node, substituting your project's full path.

```powershell
& "$env:ProgramFiles\AgentGrid\agentgrid-node.exe" terminal allow --directory 'C:\Projects\Example'
```

This grants the local Master access. For a remote Master, add `--master "Studio PC"` using its unique paired name. The grant binds to the paired credential. Pairing alone grants no terminal access. Missing, linked or ambiguous directories are rejected. Each project and Master needs its own grant.

In the Master, open the project, choose its host folder, open **Project terminal**, select a shell or installed agent CLI and press **Start**. Windows supports cmd (default) and Windows PowerShell. Unix supports sh (default), bash and zsh when installed under `/bin`. Use **Split pane** for a second independent shell. In each pane’s command area, the sliders icon opens **Terminal controls** for navigation keys and resizing. Those controls affect only that pane. Each pane starts separately. **Close pane** (×) stops that shell and expands the remaining pane without restarting it. **Close session** stops the shell but keeps its pane available for a restart.

Leave the terminal open, switch projects in the Master and open another **Project terminal**. The window title identifies the project and host. Each window keeps its original working folder and sessions. Return to the corresponding project before adding selected output to a draft.

### Start an agent without typing a command

Open the selector in **Project terminal** or a workspace **+ Terminal** tab. Choose **Claude CLI**, **Codex CLI**, **GitHub Copilot CLI** or another installed provider and press **Start**. Each pane has its own selection. For example, run Claude in one pane and Codex in the other. To switch programs, close the session first. Hover over the selection to confirm the executable path.

The selected project node checks its own installation paths after terminal access is granted. Open the selector again after granting access or installing a CLI. A remote node may need updating to discover newer providers. Discovery runs no commands. Starting an agent uses its normal interactive sign-in on that computer. It does not start a cloud job, attach to a task, or pass a task's credentials or automation arguments. On Windows the selector requires a native executable. Use **CLI profiles** for interpreter-based launches.

### Live terminal

Closing either pane returns keyboard focus to the remaining live shell. If another shell finishes starting while you’re typing, your current pane keeps focus.

After **Start**, type directly in the pane. While the live screen has focus, keys such as **Ctrl+P** and **F6** go to the running program. Press **Ctrl+Shift+T** to leave direct input and use workspace shortcuts again. macOS Command shortcuts remain available. The running program controls the screen, including colours, cursor position, menus and alternate screens. Resize the window or split the pane to change the PTY dimensions automatically. Scroll the mouse wheel to review history. Use **Ctrl+Shift+V** to paste. Multiline text, control characters and long pastes open in the draft for review. A program may disable colours through its settings or environment. Terminal graphics protocols and clipboard access from remote applications are disabled.

### Transcript and command tools

Use **Ctrl+Shift+T** or the document button to open a selectable transcript. The same session keeps running. Use the view button again to return to the live terminal. Full-screen redraws may appear repeatedly in the transcript.

Quick commands fill the input for review. **Send** adds a carriage return. **Ctrl+C** sends an interrupt character. For interactive programs such as Claude Code and Codex, use the arrow, Tab, Esc and Enter buttons to navigate prompts without sending the command draft. Set the dimensions and press **Resize** for 20–300 columns and 5–100 rows. Select text and use **Use selected output** to add it to the prompt draft. Review output for secrets or untrusted instructions before submitting.

**Reconnect** reads the same session. Closing the window requests closure of its sessions. To withdraw consent, repeat the original grant command with `revoke` in place of `allow`, including the same Master name if used. The node checks access on each operation and checks idle sessions every five seconds. Revoking access cannot undo commands already executed or stop detached processes.

## Run another CLI

Choose the project computer and open **CLI profiles**. With the same terminal grant, AgentGrid looks for the supported local provider commands, plus `cursor-agent`, `gemini` and `hermes` on the node without running them. Select a result or enter a profile name, an executable name or absolute path on the node, and one literal argument per line. Blank lines are skipped. There is no implicit shell or variable expansion. Windows requires a native executable. For a script, choose the interpreter explicitly and supply the script path as an argument.

**Save profile** stores up to 32 named profiles on this Master and replaces a matching name. **Remove** deletes the named profile. Do not put credentials in arguments. Check the computer, folder and arguments before choosing **Launch program**. These programs run with the node account's full terminal permissions. Discovery and profile creation do not register a structured provider or configure AgentGrid tools, delegation or shared memory.

**Detach** suspends polling while the process continues. **Reconnect** reads the original session without resending input. The node reaps sessions after 15 minutes without client activity. **Stop program** and closing the window request termination. After expiration or node restart, launch a new process explicitly. Arbitrary CLI profiles cannot be converted into AgentGrid chats.

## Continue a chat in the terminal

For a finished local Codex or Claude Code task, choose **CLI session** and review the target before choosing **Resume session**. The original Master, node, provider installation, working folder, terminal grant and a native session UUID are required. Hosted jobs, bots and installations with custom startup arguments are unsupported. The provider must still have its own session history and be signed into the same account.

This opens the provider's native resume command without a new prompt. AgentGrid reserves the session on that node so a structured chat turn and native handoff cannot run it simultaneously. Independent shells and separately launched programs are outside that reservation. The terminal has the node user's permissions and does not inherit AgentGrid chat approvals.

Choose **Hibernate** when idle to stop the terminal and release the reservation. **Resume session** starts the provider again from its saved history. Unsaved input and process state cannot be restored. **Return to chat** requests shutdown without sending a prompt. Continue in the original conversation with a new message when ready. The chat does not import terminal output automatically. If disconnected, wait for the node to release the session before continuing.

## Script an approved session

This PowerShell example uses the local owner's initialized node and an already approved working directory.

```powershell
$folder = (Get-Location).Path
$id = [guid]::NewGuid()
agentgrid-node terminal create --local true --id $id --directory $folder
agentgrid-node terminal send --local true --id $id --sequence 1 --text "echo hello`r"
agentgrid-node terminal read --local true --id $id --cursor 0
agentgrid-node terminal resize --local true --id $id --columns 120 --rows 32
agentgrid-node terminal close --local true --id $id
```

For remote operations omit `--local true` and point `AGENTGRID_TERMINAL_CONFIG` at a private paired endpoint JSON file containing `hosts` (an array), `port`, `fingerprint` and `token`. Protect it as a Master credential. The CLI does not use the provider's task configuration.

- Read the JSON response's `error`, `closed`, `output`, `cursor`, `truncated` and `nextSequence`. Use the returned cursor for incremental reads. Replace `read` with `wait` to wait for output or closure with a bounded `--timeout` in seconds. Output includes raw terminal control sequences.
- Send raw input using `--text` or `--stdin true`. Include the shell's line terminator to execute a command. The node queues up to four pending messages of at most 16 KiB UTF-8 each. Acknowledgement means queued, and command completion must be checked separately.
- Send sequence numbers start at 1. On connection loss, read the session before retrying. Repeating the most recent sequence with identical input is safe. Older, conflicting and skipped sequences are rejected. Use a new UUID for each new shell.
- A node retains up to eight sessions and the last 65,536 UTF-16 units of each transcript in memory. A stale cursor returns the retained tail with `truncated` set. Sessions expire after 15 minutes without client operations or when the node stops. A node restart loses all sessions. The last 1,024 retired identifiers are reserved against late creation retries.
