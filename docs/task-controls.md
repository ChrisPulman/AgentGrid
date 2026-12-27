# Task controls and history

Press **Enter** to start a task. **Shift+Enter** adds a new line. You can submit text, files or both. With files alone, AgentGrid asks the agent to review them and describe what it finds.

Use **Ctrl+Shift+D** to [dictate a prompt](dictation.md) or **Ctrl+Shift+F** to [reference a project file or selected lines](project-references.md). On macOS, **⌘** also works in place of **Ctrl**.

## Change direction or plan the next step

While a task runs, **Enter** uses the highlighted action. Hover over an icon to see its name and shortcut.

- **Steer** sends your guidance to the current task. This is the initial default.
- **Queue** saves a follow-up for after the current task finishes. To use Queue by default, open **Settings → General → Prompt** and select **Enter queues a prompt while a task is running**.
- To send a queued item now, choose **Steer** on its row. Its attachments go with it. Check the queue if delivery fails.

## Pause the whole task

Choose **Pause** to hold the leader and all working nodes. **Pausing…** stays visible until every active run has paused or finished. A disconnected node can delay confirmation. An external job that cannot be interrupted finishes before confirming the pause.

Choose **Resume** to continue. AgentGrid restarts interrupted agent attempts in the existing workspace and reuses their sessions when available. Check any external actions that were in progress before resuming. **Stop** stays available throughout the pause.

Keep the Master and nodes on matching versions. The pause controls and steering attachments use protocol version 4.

## Return to a task

The Master saves received messages, worker replies, task status and queued follow-ups locally. Reopen the task to read its history even while a node is offline. A paused task stays paused across restart. Deleting the task removes the saved conversation and its queue. Keep sensitive information out of prompts and protect the Master's local data folder.
