# Worktrees from the task CLI

Create an isolated checkout on the paired AgentGrid node.

```powershell
agentgrid-node task worktree create --id <uuid> --directory <absolute-source-checkout> --target <absolute-new-folder>
```

The source and target paths belong to the paired node. The target must be outside the source checkout. AgentGrid creates the branch `agentgrid/branch-<uuid-without-hyphens>` at the source checkout's current `HEAD`. Git must be installed on the node.

The CLI uses the pinned endpoint and owner credentials in `AGENTGRID_TASK_CONFIG`. The node's existing project permissions apply. A read-only node returns a `refused` JSON response and exit code 1. Successful creation returns a `worktree` JSON response containing the target path in `text` and the request UUID in `taskId`.

Reuse the UUID, source and target when retrying a request after an interrupted connection. A matching registered worktree is returned without resetting its branch or changing its files. Source commits made after the original request do not move that worktree. A different branch, unrelated repository, unregistered directory or conflicting target is refused. The CLI does not delete checkouts or overwrite files.

Invalid arguments return the common usage error. Authentication and transport errors use the task CLI's common machine-readable error envelope. A transport failure leaves the result unconfirmed. Reconnect and retry the same request to check whether the checkout was created.
