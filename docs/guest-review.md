# Guest review

Use **Browser → Guest review** in the Master to ask someone to review one conversation. Keep the Master running during review. The guest does not need an AgentGrid account or access to a node.

## Create the invitation

1. Select the conversation in the task list. In **Guest review**, choose **Capture history**.
2. Inspect the entire preview. It shows the bounded history of user messages and main agent answers from this thread. Earlier history inherited from another branch, tool events, approval controls and the project diff are excluded. Text in an answer may still contain sensitive material. Do not share a preview that exposes it.
3. For a local browser, leave the origin at `http://127.0.0.1:8791`. For a remote guest, configure your own trusted private HTTPS tunnel to that loopback port. Set the guest origin to the exact HTTPS origin, without a path or trailing slash. Use a dedicated origin. The tunnel operator must be trusted with the conversation and authentication headers.
4. Confirm the preview and choose **Create guest link**. Transfer the link privately. Anyone with a copy can read this snapshot and submit replies for 30 minutes. The browser removes the credential fragment from the address bar after opening the link. Keep the original link private and clear it from your clipboard.

The snapshot stays fixed when you select another task or receive new messages. The guest has no endpoint for browsing projects, controlling tasks, answering approvals or choosing a different thread. To share a new snapshot, finish reviewing queued replies, revoke the invitation, and capture again.

## Review a submission

Open **Reply queue**. Review the message, filename, size and available text preview. Each submission allows up to 4,000 characters and one optional file of up to 256 KiB. A file can be submitted by itself. Use a simple filename of up to 100 characters with letters, digits, spaces, hyphens, underscores and periods. A filename cannot start or end with a space or period. Do not include a directory. The queue holds up to 16 pending submissions.

**Reject reply** discards the submission. **Accept and send to provider** uploads the accepted attachment to the required nodes and queues a follow-up on the original conversation using the normal task queue. The message is labeled as untrusted guest content. Inspect submissions carefully before accepting. The text viewer never executes attachments. Binary files have no text preview. If the connection fails during upload, check the original task before retrying.

Closing the review window leaves the invitation active. Reopen it from **Browser** to moderate replies or revoke access. **Revoke guest access** stops new requests, cancels pending delivery and discards unaccepted submissions. Expiry and Master shutdown also end access. Revocation cannot recall copies already seen by a guest, bytes already uploaded during acceptance, or orders already accepted into the task queue. Invitations and pending submissions are held in memory.

## Reuse the listener after revocation

Revocation withdraws the invitation immediately. If a new share reports that the previous link is closing, wait for the listener to finish shutting down and retry. Capture the intended conversation and confirm the new snapshot before distributing a fresh link.
