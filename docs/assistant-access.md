# Connect an external assistant to the Master

AgentGrid offers a local MCP server over standard input and output. It is off until the desktop owner approves a client. The Master must stay open. No public port or node owner credential is needed in the assistant.

## Try a read-only client

1. Open a project with a connected orchestrator and a folder on its host. Select a task from that project on the same host.
2. Open **Settings → General → Connections → Assistant access**. Give the client a recognizable name and select **Use read-only access**.
3. Review the target. Enable sharing of the selected conversation only if the assistant may read its public status and final answer. Confirm the session permissions and create the grant.
4. Copy the generated configuration into the intended assistant's private MCP settings and hide it. If needed, set the command to the absolute path of your installed `agentgrid-node` executable. The executable must run as the same OS user on the same computer as the Master.
5. Start the client, initialize MCP and list tools. Only `projects_list` and `tasks_events` appear. Call `projects_list` with `{}`. Use the returned `sharedTaskId` as `taskId` in `tasks_events`. An unshared task or a launch request will be refused.
6. Open **Clients & audit**, select the client and revoke it. The next operation will be denied or the connection will be unavailable. Existing work remains under desktop control. Cancel it separately when necessary.

Each configuration contains a bearer token. Protect the clipboard and client settings. Never add the configuration to project files, prompts, logs, agent bundles or launched provider settings. Anyone holding a copy under the same OS account can use its approved actions. The Master retains only a token digest in memory. Restarting the Master invalidates all clients, including saved configurations. Closing the access window alone leaves grants active.

## Available tools

| Tool | Arguments | Result and boundary |
| --- | --- | --- |
| `projects_list` | Empty object | One project ID and name, plus the optional shared task ID. No paths, credentials or repository URL. |
| `tasks_launch` | `projectId`, `requestId`, `prompt` | Starts a new read-only task on the pinned orchestrator. Returns a Master-issued task ID. |
| `tasks_message` | `taskId`, `requestId`, `prompt` | Sends text to an active task launched by this client. Sharing an existing task never grants steering permission. |
| `tasks_events` | `taskId`, optional `after` | Polls public milestones for an owned or explicitly shared turn. Pass back the returned cursor. The latest phase and completed answer are included even if no new events arrived. |

IDs are nonempty UUIDs. Generate a new request ID for each intended mutation. Retry with the identical request ID and contents to retrieve a confirmed receipt. An uncertain operation reserves the ID and cannot be repeated automatically. Inspect the desktop before deciding whether to submit new work. Extra fields, duplicate keys, empty prompts, prompts over 8,000 characters and negative cursors are refused. MCP results contain JSON in text content.

## Trust and limits

The client cannot choose a different directory, agent, model, memory binding, worker, permission level or provider command. The Master rechecks the original project mapping and agent settings. The node requires a ready local provider on the selected host. Hosted providers are excluded. External launches start fresh without inherited sessions, shared memory, attachments, selected tools or goals. AgentGrid ignores delegation plans from these tasks. Human approvals stay with the desktop. Provider-native capabilities remain subject to the provider's own sandbox and local configuration.

The bridge supports up to 32 concurrent grants, one local pipe exchange at a time and a 15-second exchange deadline. Each grant accepts up to 256 mutation IDs and retains 128 public milestones. The answer preview is limited to 16,384 UTF-16 units. A truncated result signals dropped milestones or clipped text. Reasoning, tool arguments, approval answers and credentials are excluded from event metadata. A final answer may itself contain sensitive information.

The private Master profile keeps the latest 300 audit entries in `mcp-audit.log`. They identify the client, action, timestamp and scope without recording prompts, tokens or answers. The log persists across restarts. Revocation stops future access and does not undo operations already accepted.
