# Inspect conversations from the CLI

Use the existing paired owner credential file in `AGENTGRID_TASK_CONFIG`.

```powershell
agentgrid-node task thread list
agentgrid-node task thread show --id <uuid>
```

`list` returns one JSON object containing up to 256 summaries known to the selected host. Each includes its identifier, current phase, original prompt, previous turn, queue order identifier (`orderId`), project identifier and orchestrator label. It does not combine conversations from other disconnected hosts.

`show` attaches to the selected host's retained event stream, replays it through an ordered confirmation barrier and returns one JSON snapshot. The snapshot contains the current phase, latest sequence, public answer, public event history and pending human approvals. The command does not start an agent or answer approvals. A pending approval returns exit code 6, an unknown conversation returns 5 and successful inspection returns 0. A failed agent turn is still a successfully inspected snapshot, with its failed phase in the response.

The history contains the newest 128 public events, each limited to 2,048 UTF-16 characters. The answer contains the first 65,536 characters. Pending approval summaries are limited to 64 entries, with title and detail individually bounded to 2,048 characters. Reasoning text is excluded. The `truncated` flag indicates any output limit reached. The host may retain less than the original provider session. Use the desktop conversation for further context and approvals, or the separately permissioned approval command.

Authentication failures and disconnected clients use the existing machine-readable task command error envelopes. Inspection is read-only and can be retried after reconnecting. Credentials remain in the paired configuration file.
