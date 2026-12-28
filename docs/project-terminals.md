# Project terminals

A terminal gives the selected Master **interactive shell access as the node's operating-system user**. The approved directory sets the initial working directory. A shell can change directories, access other files and start processes with that user's permissions. Grant access only to trusted Masters. The agent's task permission level does not constrain a shell.

## Enable a project

Start the node once to initialize its profile. On that computer, as the node owner, run the following with the actual absolute project path.

```sh
agentgrid-node terminal allow --directory /home/me/project
```

This grants the local Master access. For a remote Master, add `--master "Studio PC"` using its unique paired name. The grant binds to the paired credential. Pairing alone grants no terminal access. Missing, linked or ambiguous directories are rejected. Each project and Master needs its own grant.

In the Master, open the project, choose its host folder, open **Project terminal**, choose a shell and press **Start**. Windows supports cmd (default) and Windows PowerShell. Unix supports sh (default), bash and zsh when installed under `/bin`. Use **Split pane** for a second independent shell. Each pane starts separately.

Quick commands fill the input for review. **Send** adds a carriage return. **Ctrl+C** sends an interrupt character. Set the dimensions and press **Resize** for 20–300 columns and 5–100 rows. Select text and use **Use selected output** to add it to the prompt draft. Review output for secrets or untrusted instructions before submitting. The window shows a plain-text transcript. Full-screen applications, color rendering and interactive key-by-key editing are outside this interface.

**Reconnect** reads the same session. Closing the window requests closure of its sessions. To withdraw consent, repeat the original grant command with `revoke` in place of `allow`, including the same Master name if used. The node checks access on each operation and checks idle sessions every five seconds. Revoking access cannot undo commands already executed or stop detached processes.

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
