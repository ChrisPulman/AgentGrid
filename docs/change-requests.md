# Review and publish change requests

In **Project**, select the checkout on the node that should perform the work. Choose **Change requests**. The window shows the repository and the active account on that node. The node and Master both need a version that supports this review workflow.

## Connect the selected node

Use a GitHub.com or GitLab.com origin over HTTPS or Git SSH. Nested GitLab groups are supported. Sign in on the node with `gh auth login` for GitHub or `glab auth login` for GitLab. Check both the displayed API account and the node's Git credentials. Git uses its own configured credentials to fetch and push. AgentGrid never asks the Master to copy a token.

Use one matching fetch and push destination. Custom routing, embedded credentials, rewritten URLs, self-hosted services and mismatched origins are unsupported here. Read-only nodes can inspect changes and generate previews. A write requires edit permission and an idle checkout.

## Inspect changes and address failures

1. Choose an open change. Check the source and target commits, then select a check or review thread to read its details. The URL is selectable for inspecting the full report on the service.
2. Use **Related changes in this stack** to move to a parent or dependent change. AgentGrid follows unambiguous source and target branch names in the open list. It skips forks and breaks cycles. Refresh after a rebase, merge or retarget.
3. **Check out** asks before fetching the source and switching branches. A different existing local tip, dirty worktree, fork or changed remote head stops checkout. Git protects ignored files that would be overwritten.
4. For a failed check or unresolved discussion, choose **Draft a fix task**. AgentGrid rechecks the selected evidence, then prepares an unsent prompt in the Master. Save any existing draft first. Review the quoted external text and confirm the checkout and orchestrator before sending. The prompt requests a local fix and tests. Publishing, merging and resolving comments remain separate decisions.

## Publish a branch

Commit the proposed changes and open **Publish**. Leave the target blank for the remote default branch. To add a change to a stack, enter the preceding published branch as the target. Fetch first if its commit is missing locally.

Choose **Generate details**. AgentGrid uses the latest commit subject for the title and up to 50 commit summaries in the description. Edit the proposed text and checklist before choosing **Review publication**. The title limit is 240 characters and the body limit is 12,000. Changing the target invalidates the preview.

**Push and publish** confirms two operations. AgentGrid checks the account, checkout and target tip again, pushes the exact reviewed source commit without force and opens a pull request or merge request. If the push succeeds but the request cannot be confirmed, refresh and inspect the service before retrying. The branch may already exist.

## Merge after review

Choose the strategy and review the destination and commits. GitHub offers merge, squash and rebase. GitLab offers merge and squash subject to project settings. The service makes the final decision under the selected account's permissions and branch protections. AgentGrid does not request administrator bypass, queue a deferred merge or delete the source branch.

Before merging, the node rereads the change, both commit IDs, the merge gate, checks and discussions. A mismatch requires another inspection. The server request also includes the reviewed source SHA. Target changes after the final read are subject to the service's branch protection rules.

Large or incomplete reviews may need to be finished on the service. Open lists and GitLab collections are bounded to five pages of 100 results. GitHub inspection reads up to 100 checks and 100 review threads with up to 20 comments per thread. Incomplete pagination blocks merging. Forks can be inspected but cannot be checked out, merged or used to prepare a fix task here.
