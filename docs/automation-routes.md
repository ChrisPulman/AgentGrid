# Automation routes

Open **Task tools → Automation → Create automation** in the Master sidebar. Select the project, primary orchestrator and permitted workers first. Each route captures the same task settings used for workflows, including permissions, memory and per-task budget. Use a dedicated least-privilege node and a trusted project for unattended work. Only the configured instructions and validated event metadata are included in the prompt. Treat any repository or service content an agent reads as untrusted.

## Recurring tasks

Choose `cron`, enter a numeric five-field schedule and specify a system time zone such as `UTC`. For example, `0 9 * * 1-5` runs at 09:00 Monday through Friday. The fields are minute, hour, day of month, month and day of week. Lists, ranges, wildcards and steps are supported. Sunday is 0 or 7. Restricting both day fields matches either day rule. A wildcard-leading day field uses the intersection. The scheduler skips nonexistent daylight-saving times and uses the earlier occurrence of a repeated time.

The Master must run to process deliveries. Closing the editor leaves automation running. After a restart, overdue schedules coalesce into one occurrence. An overlapping scheduled occurrence is logged as skipped. Different routes may run concurrently subject to node capacity. Pausing a route skips queued work and stops new deliveries. It leaves an already dispatched task running. Re-enabling schedules the next future occurrence.

## GitHub webhooks

1. Select `issues` or `pull_request`. Enter the exact repository in `owner/name` form and one action such as `opened` or `synchronize`. Use a separate rule for each action.
2. Generate a fresh random secret for this route (32 to 256 UTF-8 bytes). Enter it in the masked field. Never put it in the prompt, URL or repository.
3. Create the route and copy its loopback URL. Check the listener status. The listener uses port 47837 on 127.0.0.1 only. An external GitHub server needs an operator-managed HTTPS relay to this endpoint. Expose only the intended route, preserve the original body and headers, restrict accepted sources, and apply rate and request limits at the relay. AgentGrid does not publish or configure a public endpoint.
4. Configure the GitHub webhook for JSON with the same secret and the selected event. When waiting on a named PR check, also subscribe to check runs. Only completed check runs for the exact name and head commit release the wait on success. A failed check keeps the task on hold until a successful result arrives. Send the PR event before the check result. Use trusted checks with unique names. This feature does not verify the check publisher or replace repository branch protection.

The receiver requires a POST, an unmodified JSON body up to 256 KiB, a UUID in `X-GitHub-Delivery`, an event type in `X-GitHub-Event` and the matching `X-Hub-Signature-256`. It verifies the signature over the raw bytes, checks the signed object and repository, and rejects duplicate fields and unsupported actions. Unsupported events, including GitHub's initial ping, do not create tasks. The transport admits up to eight requests at once with ten-second deadlines.

Each accepted delivery is journaled before acknowledgement. Duplicate delivery IDs and previously accepted signed bodies are rejected per route, including after restart. This protects against changing the unsigned delivery header. GitHub does not sign a delivery timestamp, so a previously unseen valid body cannot be dated by signature alone. Use distinct secrets for different routes. A response timeout can occur after a request was accepted. Check history before attempting recovery.

## Prechecks, session reuse and recovery

Enable **Require clean Git tree** to ask the pinned node for its current checkout state before every attempt. Missing folders, pending changes and merges block dispatch. The check observes the checkout at that instant and does not lock it. The Master revalidates the project mapping and provider settings before sending. Each route runs one task at a time.

Session reuse continues the latest successful conversation on the same route and issue or PR number. Schedules reuse only their own previous successful conversation. If the provider has no session ID, the Master passes the conversation history. If the original conversation is unavailable or has advanced elsewhere, review the blocked delivery.

Select a route to inspect its delivery history. Open its child conversation for the provider transcript. **Retry delivery** creates a new attempt for a failed or blocked delivery and repeats prechecks. Inspect partial effects first. An attempt with an unknown outcome is never automatically resubmitted. Restore the original connection and retain child history for reconciliation.

The Master keeps routes, captured settings, webhook secrets and delivery fingerprints in the private profile file `automation.json`. This file contains credentials in plaintext. Protect the profile and its backups. Concurrent saves from stale Master instances are refused. The journal stops accepting writes at 16 MiB. Before replacing a journal, disable the original webhooks, reconcile any outstanding tasks and rotate secrets so historical signatures cannot be accepted again.
