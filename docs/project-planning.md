# Project planning

Choose a project and open **Project planning**. Each service has its own account, search and editor. Connection details stay in the open window. A connection loads issues only when you press **Connect and load issues**. Switch services to connect another tracker, then use **All trackers** to search the loaded snapshots together. Open a result to return to its original service.

## Connect a tracker

| Service | Target | Account and scope |
| --- | --- | --- |
| GitHub | `organization:owner/repository:123` or `user:owner/repository:123` | Use a token with project and repository issue access. The number is the GitHub Projects v2 board number. Only issues in the named repository are shown. Cards from other repositories, pull requests and draft cards are excluded. |
| Linear | Team UUID | Use a personal API key for that team. The board uses the team's issue workflow states. |
| Jira Cloud | Project key | Enter the HTTPS site, Atlassian account email and API token. The adapter uses the v3 enhanced search API. |
| Jira Server or Data Center | Project key | Enter the HTTPS site including any context path and a personal access token. Requires a deployment supporting bearer tokens and REST API v2. |

Use the minimum access needed. Verify the Jira host before submitting credentials. The Master does not follow redirects, share cookies between services or install tracker credentials on an AgentGrid node. Disconnect before changing account. Closing the window clears its connections.

## Find and edit issues

**Board** groups items by workflow state. **List** shows a compact view. Search matches the key, title, description or state locally. Press **Refresh** for a new snapshot. Selecting a card opens its description and tracker URL. **New issue** opens the create editor.

Choose **Save draft** before navigating away or refreshing. Drafts and links are stored in the private Master profile, separately for the project, service, target, login and credential. Rotating a token starts a separate local scope. Each issue has one saved edit and each scope has one unsent create draft. **Discard draft** restores the loaded version. Disconnecting leaves saved drafts on disk.

**Review tracker change** previews the exact title, description and destination. No remote write is sent until you approve. Edits check the issue's original scope and revision immediately before writing. A stale draft stays local. Copy your text, refresh, discard the old draft and reconcile the changes before reviewing again. A competing update can still occur between the provider read and write. The editor changes title and description only. Jira Cloud description replacements use plain paragraphs and may lose rich formatting.

Creating a GitHub issue and adding it to a project are separate operations. If attachment fails, check the repository for the created issue and add it to the project before attempting another create. For all services, inspect the remote result after timeouts or partial failures. Rate limits show a retry time. Wait until that time and refresh manually. AgentGrid never automatically resubmits a write.

## Link a checkout and launch a task

Create a local checkout in **Task worktrees** first. Select an issue, choose a worktree and press **Save link**. **Unlink** returns the issue to the original project without deleting the checkout. Removed or archived worktrees cannot receive new tasks.

Choose an orchestrator with a checkout and press **Review planning task**. Review the computer, path, permissions and issue text before starting. The task uses the last remote issue snapshot, independently of any unsent draft. It runs read-only without workers and treats issue content as untrusted. The editor retains the latest task ID. Starting a task never writes a comment, updates the tracker or changes the issue state.
