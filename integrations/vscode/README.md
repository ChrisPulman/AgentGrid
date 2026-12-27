# AgentGrid Editor Context

Run **AgentGrid Send Selection** from the command palette in a trusted local workspace. Match the project and host, choose a new or existing task, and review the plain text preview before sending.

The desktop bridge is disabled until the local user sets `AGENTGRID_EDITOR_TOKEN` to a secret of at least 32 characters and restarts AgentGrid. Enter the same secret with **AgentGrid Set Local Bridge Token**. The token stays in VS Code SecretStorage.

Progress appears in a cancellable notification. Cancelling progress leaves the grid task running. Use **AgentGrid Open Changed File** to navigate current working tree changes. Existing edits can appear in this list.

Only local files in exactly matched projects are supported. Untitled files must be saved first. Unsaved selected text is shared as an explicitly labelled snapshot. Ignored files, linked paths and untrusted workspaces are rejected.

See `docs/issue-9.md` in the AgentGrid source repository for setup, packaging and recovery.
