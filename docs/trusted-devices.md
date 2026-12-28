# Trusted devices

Use a separate pairing for each desktop or CLI that needs ongoing access to a node. Pairing gives that client Master privileges within the node owner's limits. A paired client can browse folders and run agents as the node user. For temporary access to just the active task, use browser sharing. Its session and expiry are independent of these registrations.

## Pair a desktop or CLI

On each node open **Trusted devices** in local node settings, or run `agentgrid-node pair`. Give the full one-use line only to the intended client. It expires in ten minutes. Creating another code replaces the outstanding offer. Keep the full line out of command history, logs and tickets.

On a desktop, add each computer in **Settings → Computers** using a fresh code. Open a project and select the paired computer's native folder. Select its agent as the orchestrator to run work there. Leave the remote node running independently of the desktop if you need to disconnect.

For CLI access, run each pairing command and paste its own full `agentgrid://` line on standard input. The client stores the returned credential privately under the task profile directory. Use `AGENTGRID_TASK_PROFILES` for a separate local profile.

```sh
agentgrid-node task environment pair --name office
agentgrid-node task environment pair --name build
agentgrid-node task environment list
agentgrid-node task --environment office browse
agentgrid-node task --environment office browse --directory /work
agentgrid-node task --environment build catalog
```

Pairing leaves the default selection unchanged. Use `task environment select --name office` to change it. Browse uses the selected node's filesystem. Use the native folder from its response and an installation ID from that same node's catalog. For example, in a POSIX shell set `INSTALLATION` to the selected ID and keep the UUID for reconnecting.

```sh
id=$(uuidgen)
printf '%s\n' "$id"
printf '%s\n' 'Summarize this checkout.' | agentgrid-node task --environment office submit --id "$id" --installation "$INSTALLATION" --directory /work/app --permission ReadOnly
agentgrid-node task --environment office status --id "$id"
agentgrid-node task --environment office events --id "$id"
```

The desktop reconnects automatically. A new CLI process can use the same environment and task UUID after the original process exits. The node must remain online. Work that needs human approval may wait. A node restart or history trimming can remove results. Check retained state before resubmitting. See [task automation](issue-11.md) for retention and approval details.

## Optional relay

AgentGrid tries known direct addresses first, giving private addresses an initial head start unless the desktop has an explicit address preference. If the direct connections fail, an optional local SSH forward can carry the same pinned TLS protocol to that node. For example, use an authenticated SSH profile on the node host, verify the SSH host key and leave this tunnel running.

```sh
ssh -N -o ExitOnForwardFailure=yes -L 127.0.0.1:54781:127.0.0.1:47821 office-host
```

Replace 47821 with the node's listening port. In the paired computer's **Connection** panel, enter 54781 under **Fallback relay** and choose **Save and reconnect**. Use zero to disable it. CLI clients can pair through a tunnel using `agentgrid-node task environment pair --name office-via-ssh --relay-port 54781` and a fresh ticket. A relay reaching a different node fails certificate verification. A rejected credential cannot be repaired by changing routes.

The owner operates the SSH tunnel. AgentGrid stores its loopback port and retries direct routes on the next connection. It does not move an active stream between transports. Dedicated SSH and WSL profiles keep their existing isolated route. Use a current AgentGrid build at both ends for relay reporting.

## Inspect and revoke

On the node choose **Refresh devices** or run `agentgrid-node masters`. Compare the device ID with the desktop's connection panel or the CLI's environment list. An idle CLI registration normally shows offline between commands. Presence reflects authenticated sessions. Relay labeling comes from the client greeting and is informational.

Choose **Revoke** beside the intended device, or run `agentgrid-node revoke --device ID`. A name works only if it identifies one registration. The node refuses the old credential on reconnect and drops existing connections on its next authorization check. Other devices and temporary browser access remain independent. Review active jobs separately if they should also stop.

Run `agentgrid-node task environment forget --name office` to remove local profile data after removing dependent project aliases. Forgetting deletes a CLI-managed credential only. It leaves external credential files in place. Revoke on the node to invalidate a credential even if a copy exists elsewhere.
