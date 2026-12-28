# Diagnostics and repair

Open **Settings → General → Diagnostics and repair** in the Master. **Refresh diagnostics** reads the Master's current view of paired hosts. It does not connect to new machines, sign in or run a repair.

## Check health

The health report groups connection, resource pressure, disk space, update availability, provider readiness and account status by host number. Use the host selector to match that number to a machine on your grid. Host names are for local selection only. Offline observations can be stale. A ready provider can still require sign-in at submission time.

Choose a host to see a dry run. For an eligible idle machine the available action requests a reconnect or scans the installed provider catalog. Review the target and effect before approval. The Master rechecks the selected pairing and its health before acting. A changed plan requires a new review. Recheck health after the request, as a reconnect can take time and a scan cannot restore expired credentials. There is no automatic installation, account edit, permission change or forced restart.

## Understand timings

The Master measures intervals between phase events and the first observed output on its own clock. Replayed history may arrive in a burst. These samples include delivery time and cannot establish remote CPU time. Trace host aliases are assigned within the timing report and are independent of health report numbers.

This in-memory history holds up to 128 tracked lanes and 256 samples. Inactive lanes and expired samples are pruned after 15 minutes when observing events or reading a report. Clear timing history to remove samples immediately. Restarting the Master resets the history. Timing records do not retain task text.

## Review evidence

The preview is built from the running version, platform, health classifications and timing aggregates. Raw logs, account labels, addresses, pairing tokens, paths, prompts and agent output are excluded. Check the preview before using any of the following actions. Each needs its own confirmation.

- **Export** creates a ZIP containing only `diagnostics.txt` at a new location you choose. The text limit is 256 KiB. Existing files are preserved. The application does not upload the archive or delete your exported files. Use a local folder outside cloud sync for private reviews.
- **Investigation** prepares an unsent task that asks the agent to match the installed version, explain likely causes and propose verification and repair steps. The Master preserves an existing prompt, attachments, goal or account choice. Review the selected workspace, agent permissions and draft before pressing **Send**. For an investigation with restricted file access, select a read-only provider. Text instructions alone cannot enforce permissions.
- **GitHub issue** replaces the clipboard with a draft after approval and opens a blank AgentGrid issue page. Clipboard history or sync may retain a copy. No report is placed in the URL. Decide whether to paste the draft, attach evidence and submit on GitHub. Remove private details from any additional reproduction steps.

Cancelling or refreshing the snapshot revokes a pending review. Once confirmed, the approval cannot be reused.
