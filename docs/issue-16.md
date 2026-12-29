# Task usage and budgets

AgentGrid can attribute provider-reported input and output tokens to one distributed task. Select the calculator button **Task usage and estimated cost** beside the task title to see the task total and each agent on its host. Unknown reports remain unavailable. A reported zero is distinct from missing telemetry.

![Task usage in the light theme](images/issue-16-usage-Light.png)

## Set up a task or goal

Open **Budget** next to **Goal** in the composer. Enable **Enforce task budget**, then enter warning and pause thresholds. Tokens include reported input and output tokens from every leader turn and worker attempt. Zero disables that threshold. The same budget applies whether Goal is enabled or disabled. Queued tasks retain their own budget when they start.

Warning thresholds add a Budget warning to task activity once. Pause thresholds hold the leader and every active worker using the existing cooperative pause controls. No new work is assigned during the hold. Reports can arrive late, so a threshold can overshoot before workers acknowledge the pause. This is an orchestration guard rather than a provider billing cap. An unreachable worker cannot acknowledge the hold until it reconnects and may continue working meanwhile. The task stays in Pausing and dispatches no further work.

![Budget editor in the light theme](images/issue-16-budget-Light.png)

## Prices and unavailable data

Costs are estimates based solely on the explicit input and output prices per million tokens and currency you supply. Leave prices empty when unknown. Account allowance rings never provide prices. Cost thresholds require both prices and a currency. Use a decimal point for costs and prices. Rates must be between zero and one billion.

These rates apply to every agent in this task. For agents with different prices, use a conservative common rate or separate tasks with appropriate rates. Estimates exclude unreported usage and do not include provider-specific cache discounts, tools, taxes or other charges. Consult provider billing for actual costs.

The default telemetry timeout is 120 seconds after a run leaves the queue or the last changed cumulative report. Waiting for host capacity does not spend the telemetry grace period. An active attempt with no fresh usage pauses after this grace period. A finished attempt without any report also remains unknown and can hold further work after the grace. A short task may finish within the grace without reporting usage. Zero explicitly permits missing or delayed telemetry and limits then apply only to the reported lower bound.

A replayed cumulative report does not reset this conservative timer. Long running agents that report only at completion may therefore need a longer timeout. Heartbeats and quota rings do not substitute for task usage.

## Scheduled work while the Master is offline

Open **Scheduled tasks**, create or change a task, and expand **Budget per occurrence**. Save the policy with the schedule. Each occurrence receives a fresh task budget. **Run now** uses the same policy. The host of the first orchestrator enforces the budget even when the Master is closed or disconnected. The ledger, budget and hold survive checkpoint handover and host restart.

Upgrade every participating host before relying on this feature. Optional JSON fields remain compatible with older installations, but an older orchestrator cannot enforce them. The new reviewed-budget command is ignored by older hosts. Agent credentials, trust and existing permission settings still apply. Budgets do not grant additional access.

## Review and recover

A paused conversation states whether the token or estimated cost threshold was reached, or telemetry is missing or delayed. Review its usage summary and activity. Reconnecting to the host restores the conversation and its hold.

To continue, open **Budget**, enter the complete replacement policy, and choose **Apply reviewed budget and resume**. Increase the exceeded threshold or choose an appropriate telemetry timeout. Disabling enforcement and applying explicitly removes the limits. Applying an insufficient replacement immediately holds the task again. The ordinary Resume button does not bypass an exceeded budget. You can always stop the task. Changing a schedule affects future occurrences and does not change an occurrence already running.

A real retry is a separate physical attempt whose consumed tokens remain part of the task. Reattaching to the same run or replaying a checkpoint updates that run once. A failed attempt with no report stays unavailable. If a host disappears before it reports, AgentGrid cannot recover unreported provider usage and will not invent it.

## Platforms and accessibility

Windows, Linux and macOS use the same Avalonia controls and enforcement logic. Use Tab and Shift+Tab to move between the named fields and Space to toggle enforcement. The editor and usage disclosure inherit the selected theme. Screen readers receive named controls and a polite live usage summary. Headless tests verify keyboard traversal, accessible names and both themes on the build platform. Native Linux and macOS screen reader behavior still needs validation on those systems.

![Budget editor in the dark theme](images/issue-16-budget-Dark.png)

![Task usage in the dark theme](images/issue-16-usage-Dark.png)

Usage availability depends on the agent CLI and its version rather than the operating system. Keep agent CLIs current and increase the telemetry timeout for agents that report only at completion. No additional operating system permission, microphone access or external service is needed for budget controls.
