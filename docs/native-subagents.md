# Native subagents

Select the orchestrator or a delegated worker in the Master. When that provider reports its own children, expand **Native subagents** below the task cards. Select a name to inspect its parent, latest state, visible messages, tool calls and reported token counts. A native child runs inside its provider session. Only delegated AgentGrid runs get separate task cards.

| Provider | Information available | Controls |
| --- | --- | --- |
| Local Codex app-server | Child threads, streamed answers, tool events and token reports. Some versions supply only a collaboration status or summary. | An active thread and turn ID allow interruption. Codex multi-agent v2 rejects direct input. Follow-up is offered only for legacy thread spawns without an agent path field. Snapshots alone are read-only. |
| Local Claude Code | Agent tool calls, child messages, task progress and reported usage. | A local agent task ID enables Stop. Follow-up also requires the provider to advertise messaging. |
| Hosted jobs and other providers | The parent run remains visible. | Child actions require a supported provider protocol. |

**Send follow-up** addresses the selected active child. **Stop** requests interruption of that child. Neither action falls back to a command on the parent. Provider acknowledgement means the request was accepted. Watch the state for completion. A parent that is waiting for a stopped child may continue waiting until its own timeout. If confirmation times out, check the child before repeating an action.

Child counts are informational. AgentGrid keeps the provider's existing task totals and never adds the panel's numbers to them. The panel shows the latest 32,000 characters each of messages and tool details. Availability depends on what the provider sends. Child activity is stored with the parent conversation and may include project text. Saved history excludes live control identifiers. A disconnected node, paused run or expired turn can prevent further actions.
