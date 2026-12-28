# Project groups

Use a project group when a change spans several repositories, such as an API, a client and a folder of release notes. Each root keeps its own tasks, Git state, reviews and pull requests. Group operations run on the Master computer through its local node. The group never gives an agent automatic access to the other folders.

## Create a group

1. Open each repository or plain folder as a separate AgentGrid project with a local location.
2. In **Project → Project groups**, choose **New group**. Name it and select 2–32 projects.
3. Optionally set a shared branch such as `feature/shared-contract`. Choose **Save** and then **Refresh** to inspect the roots. Save changes to the selection before running group actions.

The Master stores project IDs in its private `project-groups.json` registry. A missing project remains visible. Reconnect its location or replace it in the group. Removing a group keeps the projects and their files, but the group can no longer access its retained checkpoints.

## Work in the right root

- **Align branches** shows the destination branch and roots before you approve. Each repository switches to the exact existing local branch or creates it from its own HEAD. It does not fetch, push or force a checkout. A root already on that branch stays there. Switching requires a clean checkout, including untracked and ignored files. Hidden index entries, submodules, detached HEAD and nested project paths can prevent alignment.
- **Open project** selects the exact project and local location. Review its changes in the Project tab, choose files to commit and use the existing pull request controls for that repository. Check the active project before sending a task. Each commit and PR is a separate action.
- **Add reference** opens the selected root's file picker. The current project remains the destination for the draft. Choose and review the lines to include. The prompt names the source project and its ID alongside the relative file and range. AgentGrid rechecks group membership, locations, ignore rules and file revision before sending or queueing the prompt. Removing the group invalidates unsubmitted references.
- Plain folders support tasks and references. They skip branch and Git checkpoint operations.

## Recover files independently

Use **Begin checkpoint** after alignment and before editing. Each Git root records its own starting files, including eligible uncommitted edits. After the work finishes, choose **Seal checkpoints** before committing or changing branches. Finish queued and running tasks, save open editors and stop external writers first.

Choose **Restore** on one root. Check the folder, branch and list of affected paths. Confirming restores the captured file contents and can remove files added during the interval. AgentGrid checks the branch, commit, node and file baseline again before writing. It refuses recovery if a changed file has been edited since sealing. Unrelated files and other repositories remain untouched.

- Checkpoints use local Git metadata and the existing turn checkpoint limits of 2,000 regular files, 1 MiB per file and 8 MiB total per capture. Git-ignored untracked files are outside the capture. The latest group checkpoint is available while retained among the checkout's 20 recent records.
- File recovery does not reset the index, undo commits, restore agent sessions or reverse external effects. Inspect staged changes and reload open editors afterwards.
- Each operation reports its result by root. **Retry** repeats the failed operation on that root only. If recovery fails, retry opens a new preview. Resolve the cause first. If a checkpoint is pending, return to the captured branch and commit before sealing it.
- Changes across repositories are independent. Cancellation or failure can leave completed operations in place. Refresh and inspect each root before continuing. External programs can change the checkout concurrently.
