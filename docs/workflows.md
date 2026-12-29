# Workflows in the Master

Choose the project, orchestrator, workers and task settings as for an ordinary prompt. Open **Task tools → Workflows** in the sidebar and choose **Create workflow**. Give the workflow and each step a name. Enter the instructions for each child task. Use the arrows to reorder steps, then choose **Start workflow**. Unstarted drafts live only in the editor.

For example, start with a read-only review, wait for the signal `reviewed` before drafting the release notes, then require approval for a final validation step. Mark any final housekeeping prompts as cleanup. Scope cleanup to files created by this workflow. A cleanup prompt is a real agent task and can use credits.

## Execution and decisions

- A workflow contains 1 to 32 sequential steps. Names are unique within the plan, up to 100 characters. Each prompt is limited to 8,000 characters. The editor accepts text and uses the current task settings. Clear draft attachments and references first.
- The initial delay is 0 to 604,800 whole seconds. After the delay, enter the exact signal in **Runs & timeline** if configured. The signal is a local manual checkpoint, limited to 80 characters. A required approval follows the signal. Review the step prompt, scope and earlier child output before approving.
- Each step starts a separate conversation on the captured primary orchestrator. The Master checks the original provider profiles, access and project mappings before dispatch. The node applies normal task policies and approval controls. Budgets apply per child. Workflow approval does not grant extra provider permissions. If blocked, restore the original scope and choose **Resume after policy review**, or cancel and create a new workflow.
- Two workflow children may hold slots at once per Master profile. Node scheduling limits still apply. Timed waits, signals and workflow approvals release capacity. A running child awaiting provider approval keeps its slot. Different Masters have separate limits.
- Select a timeline row for its detail. Child completion retains up to 16,000 characters of output. Open the child conversation for the transcript. Outputs are available for review and are not automatically inserted into later prompts. Use an agreed project file for larger handoffs.
- Set 0 to 5 automatic retries for a step. A confirmed failure can leave partial effects. Enable retries only for operations that tolerate repetition. A new attempt gets a fresh child ID and repeats any required approval and policy checks. After retries are exhausted, choose **Retry failed step** or **Cancel workflow**.
- Cleanup steps form the end of the plan. Success runs them in sequence. Cancellation or refusal skips remaining regular steps and continues with remaining cleanup after an active child stops. Cleanup still obeys its own gates and policies. Cancelling during cleanup skips the current cleanup step. There is no automatic rollback.

## Recovery

The private Master profile stores `workflows.json` with the plan, selected settings, child IDs, deadlines, transitions and outputs. Treat it like the project transcript. Avoid secrets in prompts or signal names. Writes replace the file atomically under a profile lock and reject stale snapshots. Keep only one active Master per profile. There is a 16 MiB journal limit. A damaged or conflicting file stops workflow progression and the Master reports an error. Preserve the file and restore a known-good copy with the application closed. Reconcile outstanding child tasks before resuming an older backup.

Closing the editor leaves the Master scheduler running. While the Master is closed, dispatched tasks may continue on their nodes. The next Master session reads the journal, checks elapsed UTC deadlines and observes existing child IDs. Keep the pinned node paired and retain child history until the workflow finishes.

Dispatch is recorded before sending. An interruption between these operations can leave an unconfirmed task. The Master never automatically resubmits an unknown attempt. Reconnect the original node and allow it to report the task. After 60 seconds without confirmation, or immediately if dispatch was not acknowledged, **Unconfirmed** lets you reconcile it. Verify independently that the task did not run before confirming absence. A manual retry can duplicate work if the original actually ran. An uncertain child reserves its slot until reconciled. This protocol cannot guarantee exactly-once effects inside an external agent or service.
