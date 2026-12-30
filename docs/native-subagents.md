# Native subagents

Select an active worker card to discuss that assignment with the orchestrator. The prompt shows the worker badge, task and host. Enter, Ctrl+Enter and Ctrl+Shift+Enter all steer immediately in this context, even when Enter normally queues. Shift+Enter still inserts a line break. The orchestrator receives the worker and assignment details along with your message and decides how to act.

Select **Orchestrator** or use **Return to project context** beside the prompt to restore normal project steering and queue settings. If the selected assignment ends while you are writing, the draft stays in the composer until you choose a new context.

The Activity bar shows the orchestrator immediately and adds a card for each delegated assignment. A badge such as **n2** identifies the worker in the orchestrator’s plan. **me** means the orchestrator took the assignment itself. Multiple cards can share a worker. A retry can open another card for the same assignment. Use the assignment ID and completion status to find the successful attempt. Older records without a node label show the assignment number, such as **#2**.

Match the badge to the same label in the Grid for the selected task. Selecting a worker shows its assignment ID and host next to the branch controls. Use the calculator button to expand task usage and estimated cost.

Roll the mouse wheel over the cards to move left or right without changing the selected conversation. Select a card to open its transcript. Hover to see the full task, assignment ID, provider, host, model, status, time, usage and last step when available.

Select the orchestrator or a delegated worker in the Master. When that provider reports its own children, a compact **Subagents** row appears below the task cards. It summarizes activity and failures across the entire lane. Select **Subagents** to choose a child and inspect its parent, messages, tools and token counts. Select the row again to fold the details away.

To hide the row for this project, open **Project → Project tools** and clear **Show native subagents**. This preference stays on this Master across restarts. The agents keep running, and questions and approvals remain visible. Turn the setting back on to see the latest activity.

Stop and follow-up controls appear only when supported. A native child runs inside its provider session. Only delegated AgentGrid runs get separate task cards.

| Provider | Information available | Controls |
| --- | --- | --- |
| Local Codex app-server | Child threads, streamed answers, tool events and token reports. Some versions supply only a collaboration status or summary. | An active thread and turn ID allow interruption. Codex multi-agent v2 rejects direct input. Follow-up is offered only for legacy thread spawns without an agent path field. Snapshots alone are read-only. |
| Local Claude Code | Agent tool calls, child messages, task progress and reported usage. | A local agent task ID enables Stop. Follow-up also requires the provider to advertise messaging. |
| Hosted jobs and other providers | The parent run remains visible. | Child actions require a supported provider protocol. |

**Send follow-up** addresses the selected active child. **Stop** requests interruption of that child. Neither action falls back to a command on the parent. Provider acknowledgement means the request was accepted. Watch the state for completion. A parent that is waiting for a stopped child may continue waiting until its own timeout. If confirmation times out, check the child before repeating an action.

Child counts are informational. AgentGrid keeps the provider's existing task totals and never adds the panel's numbers to them. The panel shows the latest 32,000 characters each of messages and tool details. Availability depends on what the provider sends. Child activity is stored with the parent conversation and may include project text. Saved history excludes live control identifiers. A disconnected node, paused run or expired turn can prevent further actions.
