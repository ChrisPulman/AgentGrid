# Task controls and history

Press **Enter** to start a task. **Shift+Enter** adds a new line. You can submit text, files or both. With files alone, AgentGrid asks the agent to review them and describe what it finds.

Use **Ctrl+Shift+D** to [dictate a prompt](dictation.md) or **Ctrl+Shift+F** to [reference a project file or selected lines](project-references.md). On macOS, **⌘** also works in place of **Ctrl**.

## Run tasks in parallel

Choose **New task** while a task is running, select the same project or another project, then choose the same orchestrator and the nodes available to the new task. Use the task list to switch conversations. Check the task title and worker card before answering a question. Approvals, steering and cancellation apply to the selected task. Each task keeps its own permission rules.

The orchestrator reserves worker capacity across projects before copying files. It favours eligible hosts with spare capacity and spreads assignments across providers. If the plan names a specific available node that is busy, the assignment waits for it. Each host also checks its agent limit, processor load, available memory and disk space. Work can stay queued while a connected host is busy. You can cancel a waiting task.

Workers edit separate project copies. AgentGrid coordinates snapshots and returning changes to the same folder within the orchestrator process. Conflicting edits can still need review. For tasks that will edit the same lines or run commands directly in the project folder, use separate Git worktrees.

## Answer worker questions

Open a pending request from the activity inbox or a desktop notification to review it with the orchestrator. The question identifies the requesting agent and computer. Step through requests with **Back** and **Next**. Each reply returns to the worker that asked. An unsent prompt keeps its original target.

For ordinary questions from a delegated Codex or Claude worker, the selected orchestrator can look up answers in your task instructions and steering messages. This uses a separate read-only turn on the selected orchestrator account and can consume provider quota. The check has no shared session, attachments, device grant or direct memory connection. It can return short answers copied from your instructions. If a field is unresolved, the entire original form comes to you. The orchestrator checks overlapping requests in order. It defers conflicting choices, negative instructions and uncertain matches to you.

Permission requests, tool forms and requests from older nodes go directly to the task’s approval controls. Your approval rules stay in force. If the orchestrator is unavailable, hosted in the cloud, or unable to answer within 45 seconds, you receive the original question. Each worker attempt can request up to four checks. Further questions go to you.

## Adjust the workspace

Use the pin on either sidebar to fold it into a narrow bar. Open it temporarily with the expand button, or choose Grid, Project, Memory or Browser directly on the right bar. Click back in the task to dismiss a temporary panel. Pin it to keep it beside the task.

Drag the inside edge of an expanded sidebar to resize it. AgentGrid remembers each width and pin independently. Narrow windows leave space for the prompt and restore your preferred widths when space returns.

## Change direction or plan the next step

The activity bar starts with **Orchestrator**. As work is assigned, match each card’s node identifier to **Grid**. Scroll with the mouse wheel over the cards to reach later assignments. Hover for details.

Select a running worker and check the assignment beside **Steer** above the composer. Your message goes to the orchestrator with that worker’s context. Queue is unavailable for a worker. Select **Orchestrator** to return to project context.

![The selected n2 endpoint assignment is named beside Steer and in Grid](images/worker-steering.png)

While a task runs in project context, **Enter** uses the highlighted action. Hover over an icon to see its name and shortcut.

- **Steer** sends your guidance to the current task. This is the initial default.
- **Queue** saves a follow-up for after the current task finishes. To use Queue by default, open **Settings → General → Prompt** and select **Enter queues a prompt while a task is running**.
- To send a queued item now, choose **Steer** on its row. Its attachments go with it. Check the queue if delivery fails.

## Pause the whole task

Choose **Pause** to hold the leader and all working nodes. **Pausing…** stays visible until every active run has paused or finished. A disconnected node can delay confirmation. An external job that cannot be interrupted finishes before confirming the pause.

Choose **Resume** to continue. AgentGrid restarts interrupted agent attempts in the existing workspace and reuses their sessions when available. Check any external actions that were in progress before resuming. **Stop** stays available throughout the pause.

Keep the Master and nodes on matching versions. AgentGrid 0.8.0 uses protocol 5.

### Install an update while paused

Wait until each working task says **Paused**. Save any unsent drafts and finish direct sessions that are outside a task. Open **AgentGrid updates** and download the update once. When it is ready, choose **Install now** for a separate local node or **Restart now** for an embedded node. An immediate update can interrupt other agents on this computer. If the node installs first, choose **Restart now** when the Master detects the new version.

For an automatic install, leave the computer idle. An embedded node also waits for five minutes without window activity and an empty prompt. After restart, reopen the task and choose **Resume** when ready.

## Return to a task

The Master saves received messages, worker replies, task status and queued follow-ups locally. Reopen the task to read its history even while a node is offline. A paused task stays paused across restart. Deleting the task removes the saved conversation and its queue. Keep sensitive information out of prompts and protect the Master's local data folder.
