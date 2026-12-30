# Activity inbox

Choose **Activity inbox** in the Master sidebar or use the tray-shaped button on the collapsed rail. The inbox collects one row per retained conversation across computers and projects. Closing it returns to your current task and draft.

When the sidebar is unpinned, choose **Show projects and tasks** to expand it over the workspace. Click outside the sidebar, including in the prompt area, to return to the compact rail. Pin the sidebar to keep it open while you work.

## Desktop notifications

Select the **AgentGrid** notification header to collapse the stack while you work. Expand it again to resume a draft reply. Scroll through pending questions and status updates, or select a notice title to open its task. Closing a notice leaves the question unanswered. You can still find it in the activity inbox.

## Find an event

The Host, Project, Agent and State filters work together. Host and Agent describe the lane that raised the pending question or most recent task transition. Project describes the inbox group. Select **Reset filters** to restore the default inbox. The timestamp shows when this Master received the latest tracked event, in local time. A conversation imported from an earlier version may lack a timestamp until its next event.

Pending approvals always sort first and stay visible even when filters exclude their host or project. Choose **Open task** to switch to the original project, conversation and relevant agent lane. Pending questions and approvals open in the orchestrator conversation. Each request identifies the agent and host that need your input. Back and Next move between requests without switching workers. An unsent worker draft keeps its original target. The inbox never approves a request.

## Organize work

Use **Organize task** on a row. These settings belong to this Master and persist in its saved conversations. The filters themselves are temporary.

| Action | Effect |
| --- | --- |
| Pin | Moves the conversation above ordinary items, below pending approvals. |
| Snooze 1 hour | Hides the item from the default inbox and silences routine notifications until the displayed local time. The open inbox checks deadlines every 15 seconds. Select Snoozed to wake a task early. |
| Settle | Marks the item read and hides it until the next task turn, lane, phase or question event. Select Settled to reopen it manually. |
| Archive | Keeps the conversation outside the default inbox until unarchived. Its tasks, files and history remain accessible. |
| Mark unread | Adds a visual reminder. Opening the task marks it read. New activity is unread when the conversation is out of view. |
| Mute workspace | Silences ordinary task notifications for the original project on this Master. Tasks without a project share the No project preference. Pending questions still follow the Master's approval notification settings. |
| Move group | Select a project and choose **Move group** to organize this row. The selection survives activity refreshes until you move the task or the destination is removed. The task retains its original checkout, agent session, sidebar project and workspace notification preference. |

Use **All** under State to include archived, settled and snoozed rows. **Needs attention** includes failed and paused tasks plus outstanding approvals. The other state filters select their respective flags. An item may have several flags at once. Deleting the underlying conversation also removes its inbox entry.

## Verification

The headless Master tests use a real local node with a scripted driver, two temporary Git repositories and isolated Master settings. They cover a pending worker approval across a restart, filter combinations, source navigation, notification isolation, snooze expiry, persisted organization and keyboard access.

```sh
dotnet test --project tests/AgentGrid.Tests --treenode-filter "/*/*/(InboxTests|AttentionTests|ConversationHistoryTests|TaskKeeperTests)/*"
```
