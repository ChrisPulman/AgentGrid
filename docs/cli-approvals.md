# Explicit CLI approval responses

Ordinary task commands leave approvals for the desktop Master. An operator can enable the separate approval command by setting `AGENTGRID_APPROVAL_CONFIG` to an absolute path to a separately supplied owner credential file. This path must differ from `AGENTGRID_TASK_CONFIG`. Protect that file with operating system permissions and supply it only to the process trusted to approve actions. Project and environment selection never supplies approval credentials.

Inspect the task with `task thread show --id <uuid>`. Review the activity and pending question. Copy its approval number and the snapshot event sequence into an explicit response.

```text
agentgrid-node task approval resolve --id <uuid> --question 7 --sequence 12 --allow false
agentgrid-node task approval resolve --id <uuid> --question 7 --sequence 12 --allow true
agentgrid-node task approval resolve --id <uuid> --question 7 --sequence 12 --allow true --text "Reviewed answer"
```

The command requires exactly one pending question and the inspected sequence to remain current. A permission request accepts no text. A single text question requires one answer. Use the desktop Master for multiple questions. Answer text is limited to 8000 characters. A decline omits answer text.

The command attaches and checks the retained events on the same authenticated TLS connection before sending. It returns `stale` with exit code 1 when the question has changed or was already answered. Inspect again before retrying a stale response. Transport errors leave the result unconfirmed, so inspect current state before deciding whether to retry. The command does not replay an answer automatically after reconnecting.

The separate configuration enables a distinct CLI capability. The host still checks the paired owner credential and task ownership. Existing owner credentials retain their host authority, so protection of the approval credential file remains an operating system responsibility. Concurrent desktop responses can win the same question. The host accepts only the first resolution and ignores subsequent responses to that question number.
