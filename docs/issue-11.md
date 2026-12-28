# Task automation

Use `agentgrid-node task` to submit a single agent turn, inspect it, follow events or cancel it. Every response is JSON. Event streaming uses one JSON object per line. The commands use the same pinned TLS connection, owner authentication and host scheduler as the desktop master. Ordinary automation leaves questions for the desktop Master. Only the [separate approval command](cli-approvals.md) can submit an explicit response. Task commands cannot raise host limits.

## Setup

Install the node binary for your platform and pair an automation owner with the host through the existing pairing flow. Use a dedicated operating system account and pairing for automation. Sign in to the agent on the host and obtain its installation identifier with `agentgrid-node task catalog` after configuring credentials below. Set the host permission ceiling to ReadOnly for review automation. ReadOnly is also the default requested by this CLI. Supervised is the only other accepted permission.

Create a private JSON file with the paired host address, port, pinned fingerprint and token. Obtain these values from the owner's saved host record in `master.json`. Its `address` becomes an entry in `hosts`. Do not commit this file, place its contents in logs or pass the token on the command line. Restrict the parent directory and file to the automation account. On Linux and macOS use directory mode 700 and file mode 600. On Windows remove inherited access and grant the automation account read access using file Properties or your deployment secret manager.

```json
{
  "hosts": ["127.0.0.1"],
  "port": 45831,
  "fingerprint": "REPLACE_WITH_PAIRED_HOST_FINGERPRINT",
  "token": "REPLACE_WITH_PAIRED_OWNER_TOKEN"
}
```

Set `AGENTGRID_TASK_CONFIG` to its absolute path. The CLI does not read the ambient desktop master configuration or accept credentials on the command line. Use the paired port rather than the illustrative port above. Provision this private file through the CI secret store when using a runner.

PowerShell

```powershell
$env:AGENTGRID_TASK_CONFIG = 'C:\private\agentgrid-task.json'
agentgrid-node task catalog
$id = [guid]::NewGuid().ToString()
'Inspect the project and report findings without changing files.' |
    agentgrid-node task submit --id $id --installation YOUR_INSTALLATION_ID --directory 'C:\work\project' --permission ReadOnly
agentgrid-node task status --id $id
agentgrid-node task events --id $id
agentgrid-node task cancel --id $id
```

Linux and macOS

```sh
export AGENTGRID_TASK_CONFIG="$HOME/.config/agentgrid/task-owner.json"
agentgrid-node task catalog
id="$(uuidgen)"
printf '%s\n' 'Inspect the project and report findings without changing files.' |
  agentgrid-node task submit --id "$id" --installation YOUR_INSTALLATION_ID --directory /work/project --permission ReadOnly
agentgrid-node task status --id "$id"
agentgrid-node task events --id "$id"
agentgrid-node task cancel --id "$id"
```

The working directory is on the host. Windows hosts require Windows paths even when the caller runs on Linux. Quote paths containing spaces. Prompts travel through standard input so untrusted content does not become shell arguments. Commands have a five minute deadline. A task continues after the CLI disconnects or times out. Cancelling the CLI process does not cancel its task.

## Continuing a conversation

Use [projects and environments](cli-profiles.md) to save targets. Prefix a remote command with `--environment NAME` to override the selected connection for that invocation. Specify the same environment for inspection and follow-up as for submission. Approval commands use their own credentials.

```powershell
$id = [guid]::NewGuid().ToString()
'Review the API surface.' | agentgrid-node task --environment office submit --id $id --project app --model YOUR_MODEL --thread true
agentgrid-node task --environment office thread show --id $id
$order = [guid]::NewGuid().ToString()
'Summarize compatibility risks.' | agentgrid-node task --environment office queue --id $id --order $order
agentgrid-node task --environment office thread list
```

Use `--thread true` for an orchestrated conversation. Shared memory also selects this mode. The default remains a standalone turn. The model is optional and applies to both modes. Check [thread snapshots](cli-threads.md) for the current task identifier. Use `follow-up` with the same options as `queue` when the previous turn must have completed successfully. A queue accepts up to 100 pending prompts and advances only after success. Use the newest child as the next parent once the queue moves on.

The host checks the original Master credential, local workspace and single-node ReadOnly or Supervised task. Bot runs are excluded. Each child inherits its parent’s model, permission, budget and memory consent. The orchestrator continues the provider session when available and otherwise supplies conversation history. Keep the parent UUID, order UUID and exact prompt until the host confirms delivery. A retry on the same retained chain returns the same child or queued order. A different prompt with the same order is refused. The response includes the order in `text`, with the parent as `taskId` while queued and the child once started. Desktop queue edits may replace pending orders.

For isolated changes use [worktree creation](cli-worktrees.md). For structured output use [validated JSON results](cli-results.md).

## Script API

`catalog` takes no options and returns a JSON array with installationId, name and usable. Select a usable installationId for submission.

`submit` requires `--id` and a target supplied by a project or by `--installation` and `--directory`. It reads a nonempty prompt of at most one million characters from standard input. `--permission` accepts `ReadOnly` or `Supervised`. `status`, `events` and `cancel` accept only `--id`. The identifier must be a nonempty UUID chosen and persisted by the caller before submission.

```json
{"taskId":"4f972e69-31c9-4b08-9e56-b72832bc0922","type":"status","text":"","phase":"Completed","answer":"The final answer","questions":[],"sequence":12,"lane":0}
```

`status` replays retained events before returning the snapshot. `answer` contains retained answer text, never reasoning text. `questions` contains approvalId, lane and question with activity and any suggested answers. `events` replays retained events from the start then follows live events. It emits numbered phase, answer, activity, lane and question events, and a final status snapshot when the task finishes or has an unanswered question. Sequence numbers suppress duplicate replay events within a connection. Consumers reconnecting must deduplicate by task identifier and sequence. The final snapshot uses the last event sequence and is not a new event.

Phases use exact enum spelling `Queued`, `Starting`, `Running`, `AwaitingApproval`, `Completed`, `Failed`, `Cancelled`, `Pausing` and `Paused`. Polling while queued or running returns success. A cancellation response confirms the host processed the request. Poll status until Cancelled because an active agent can take time to stop.

| Exit | Meaning | Recovery |
| --- | --- | --- |
| 0 | Command confirmed, including queued and running tasks | Poll until terminal |
| 1 | Task failed or cancelled | Inspect phase and text |
| 2 | Invalid options, prompt or configuration | Correct input |
| 3 | Authentication or certificate rejected | Check pairing and pin with the host owner |
| 4 | Transport failure or deadline, outcome uncertain | Retry with the same identifier |
| 5 | Host does not remember this task | Check host and identifier |
| 6 | Pending human question | Open the trusted master and answer or cancel |
| 7 | Result incomplete or invalid | Inspect the answer and local schema |

## Idempotency and recovery

Persist the UUID and original submission parameters before calling submit. Retry transport failures using exactly the same UUID and request. The host treats repeated submissions with a retained identifier as the existing task and replays its events. Changing the prompt or installation on a retry does not replace that task. Use a new UUID only for an intentionally new task.

For transient failures, retry with bounded exponential delays, for example 1, 2, 4, 8 and 16 seconds. Poll status before retrying a submission whose outcome is uncertain. Never automatically approve a pending question. End automated review processing when exit 6 appears and surface the questions for a human.

Task identifiers and idempotency are scoped to one host's retained runs. The host keeps a bounded history of finished runs and a bounded event log. Old answer text and questions can be absent after log trimming. A host restart can lose a run. Retained answers are therefore best effort, not an archival transcript. Save event output externally if complete history is required. Do not resubmit an unknown identifier automatically after restart or retention expiry because doing so may repeat work. Require an operator decision.

Host agent count, CPU, memory and permission ceilings apply as usual. The CLI does not claim to be the host's interactive user and does not bypass capacity limits. Revoke the dedicated pairing on the host to remove automation access. Replace the private credential file after re-pairing and verify the host fingerprint through a trusted channel.

No GUI changes are included. Native binaries and the same JSON interface work on Windows, Linux and macOS.
