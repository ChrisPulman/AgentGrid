# Git review

Select a local repository under **Project** and choose **Git review**. The Master uses the exact checkout selected on this computer. Connect its local node and check out a local branch. Other project locations keep their existing file review controls.

## Commit and pull request identity

AgentGrid uses a single human account for publication. The rule is always on and applies to the task host, including delegated workers. A sign-in on the Master does not sign a remote Node in to GitHub or GitLab.

| Origin | Identity required on the host doing the work |
| --- | --- |
| GitHub.com | Sign in with `gh auth login`. AgentGrid reads the active GitHub login and numeric ID and uses the corresponding GitHub private commit address. |
| GitLab.com | Sign in with `glab auth login`. The account must supply a commit email. |
| Local repository without a network origin | Configure an explicit Git `user.name` and `user.email` for the human owner. There is no server account to query. |

The authenticated forge CLI is the source of account identity for supported network origins. Git credentials used for transport can be different. AgentGrid cannot infer that an arbitrary SSH key or credential helper belongs to the same person. Unsupported network origins, ambiguous push destinations or missing account information block managed publication. Reading files and editing the project remain available.

- Both author and committer must match the account. AgentGrid rejects extra author credits, provider signatures and generated-by footers. A commit may contain an exact `Signed-off-by: Name <email>` for the verified identity. AgentGrid does not sign off automatically.
- Before creating or merging a change request, AgentGrid checks the complete outgoing commit range, including earlier commits behind a clean tip. Fetch missing history and review the branch if verification fails. AgentGrid never rewrites existing history or silently assigns another person's commits to your account.
- For local provider processes, AgentGrid supplies temporary Git settings and hooks, forwards repository hooks and disables Claude Code's automatic attribution. User and repository configuration files remain unchanged. After changing accounts, start a new turn.
- Cloud jobs and unrestricted agents receive the same instructions. Their own APIs, hosted services and commands that deliberately replace Git's environment can publish outside AgentGrid. Enforce repository-side controls when those paths also need a hard guarantee. A forge can still identify its own merge or signing service.

The optional local contribution ledger below is separate from public Git metadata. Private objects used solely to transfer workspace snapshots are never published as user commits.

## Compare changes

- **Commit graph** shows up to 300 recent commits across branches and tags. Follow the graph edges to see merges. Copy a commit ID to use it as a base.
- **Compare** accepts a branch, tag or commit. With **Include working changes** checked, the target is the tracked working tree including staged edits. Clear it to compare the base with HEAD. The comparison uses the two endpoints directly. Untracked files are excluded.
- **Saved turn** lists completed checkpoints retained on this computer for this checkout, including project group captures. Choose the turn and file, then select **Compare** to inspect its saved before and after versions. Current file contents and private conversation history are excluded.
- **Ignore whitespace** changes text comparison only. After changing settings, choose **Compare** again. Staging always uses the exact patch.
- **Show image or HTML** displays both versions of the selected file. Added or deleted files have an empty side. The HTML reader uses inert native controls without JavaScript or remote resource loading. It supports a subset of browser formatting. **Show text diff** returns to the patch.

Revision previews are bounded to 4 MB per command or file and 4 MB total for reading changed working files. A turn retains up to 1 MiB per file. A displayed text patch supports up to 50,000 rows and 16,384 characters per line. Save work and refresh if the checkout changes during a review.

## Identify contributors

In **Attribution**, choose **Enable collection** and confirm the checkout. Collection starts off for each local checkout and applies to future changes. Use **Refresh** to inspect the current changed files. Select an origin and enter any part of a task ID or worker name. The filters combine. Each file shows its most recent observed operation first.

- **Worker** identifies a returned subtask or hosted job merged by AgentGrid. Check the task ID, worker, run ID and before and after object IDs.
- **Human** identifies an explicit Master editor save. It records the save operation, without inferring who originally wrote pasted or generated text.
- **Unknown** means evidence is missing or the file versions do not match. External writes, direct edits by a provider in a shared folder, Git filters, line ending conversion and changes made before collection began can cause this.
- **Ambiguous** flags a file edited concurrently with the worker, a merge conflict or a changed HEAD such as a rebase. Review the diff before relying on an earlier label.

Evidence is per file. It describes transitions in the working copy, without assigning individual lines or staged-only edits to a person. The review follows matching blob IDs backwards from the working bytes and stops at a gap or changed HEAD. Identical bytes cannot distinguish different writers. Worker results merged on a different computer require review on that computer.

AgentGrid keeps up to 2,000 observations and 2 MiB of local metadata per checkout outside the repository. This includes paths, task and run IDs, worker names, timestamps and Git object IDs. The ledger omits file contents and prompts. **Stop and erase** disables collection and removes the checkout's retained observations on this computer.

## Stage part of a file

1. Finish active and queued work on the checkout. Save your editor changes.
2. Under **Stage and commit**, select a modified tracked text file and choose **Load hunks**. Select a hunk and check its context before approving **Stage selected hunk**.
3. Select **Show staged changes** and reload to inspect or unstage an individual hunk. Staging and unstaging change the Git index and leave the working file alone. New files, binary diffs, conflicts and file mode changes do not support individual text hunks here.
4. Enter a message and choose **Review commit**. Verify the full staged patch for that file. Confirming commits all its staged hunks, preserves unstaged edits in that file and leaves other files staged or unstaged as before.

The ordinary **Commit** button in the Project tab still commits whole checked files. Use **Git review** for partial commits. Git review leaves existing inline feedback in its original project review. Repository refreshes mark anchors stale until the original file and displayed diff match again.

## Rewrite a published branch

Use a normal push for ordinary updates. Force-with-lease can remove commits from a shared branch. Coordinate with collaborators before proceeding.

1. Fetch origin in the Project tab and check the commit graph. The local topic branch must track the same branch name on origin.
2. In **Force with lease**, choose **Inspect origin**. Review the destination, both commit IDs and the remote-only and local-only counts. The preview lists up to ten commit IDs and subjects that would leave the branch. Check the commit graph for the full context.
3. Type the exact branch name. Check the final confirmation before approving the push.

AgentGrid refuses main, master, the remote default branch, unknown default branches, ambiguous destinations and custom push routing. The preview binds a single push to the reviewed destination and exact remote commit. The push uses the reviewed local commit and an explicit expected remote ID. If the branch changes, fetch, review the new history and decide again. There is no automatic retry or unconditional force fallback.
