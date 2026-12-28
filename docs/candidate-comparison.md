# Comparing agent worktrees

Open a finished project task in the Master and choose **Compare agents**. Select two or more ready orchestrators on the computer that led the task. Enter the complete prompt and choose **Start comparison**. The selected installations use their configured accounts, models and permissions. Each receives the same prompt in a fresh session. Previous conversation text and the source session are excluded. Hosted jobs cannot directly use the local Git checkout and are excluded from this picker.

Each selected agent leads its own task. No other worker profiles or fallback orchestrators are assigned. The node's capacity and provider limits determine how many can work at once. A provider may still delegate work to itself. Git worktrees share repository metadata and do not sandbox processes. Choose trusted agents and review their permissions. Each provider turn may consume account credits.

## Compare results in the Master

Cards show live progress and reported usage. Scroll horizontally for further candidates. After a task finishes, choose **Refresh diff** to read the worktree and run Git's whitespace check. **Agent report** contains the provider's final answer, which may include its own test results. The Master does not run a project's build or test commands automatically. Check that the report still describes the files in the diff, especially if you edited them later.

Expand **Select this candidate** and choose **Confirm and apply candidate** to stage that exact result. Review the staged files in Git before committing. Use **Open task / cleanup** to inspect an individual conversation or remove its clean checkout. The original conversation keeps the latest comparison across a Master restart. Refresh the diff again before approving. **New comparison** leaves older tasks and folders intact.

If one agent fails, inspect its task for the reason and review the successful candidates independently. After staging a result, you can still refresh other previews against the original commit. The Master blocks additional staging while the source has local changes or a different branch or revision. Preserve the staged work before starting a new comparison.

## Start from a common revision

Use a project with a clean, checked-out Git branch and at least one commit. The node must allow project edits. `PrepareComparison` captures the full branch reference and commit. Pass the same `ComparisonBase` to every `CreateCandidate` request on that node. Each request needs a new absolute folder outside the source checkout and a unique `agentgrid/branch-<guid>` branch with the GUID in N format. The host checks the source before each creation and passes the pinned commit to Git.

A failed creation leaves successful siblings in place. If a connection drops, check `git worktree list` and the requested branch before retrying. Keep the worktree and branch names for recovery.

## Review and apply

`PreviewCandidate` returns the Git diff and the tree ID of the effective candidate files. It includes commits, tracked edits and nonignored new files. A private Git index keeps the candidate's staging area intact. If a staged file has additional unstaged edits, the review shows its working copy. Git reports binary files as changed without showing their contents. Inspect those files directly in the candidate folder. Reviews above 400,000 characters require manual review in the retained worktree.

`ApplyCandidate` requires the selected worktree, the original source identity and the exact `CandidateTree` from the preview. It stages the changes in the original checkout without committing or pushing. A changed candidate requires a new review. A busy host, changed branch, different source commit, local modifications or a collision with an existing file can prevent application. Inspect the source with `git status` and `git diff --cached` if the connection is interrupted. Avoid concurrent external Git operations during application.

## Retain or remove alternatives

Applying one candidate keeps all candidate worktrees and branches. Stop work and preserve any edits before explicitly removing a checkout. The existing [worktree cleanup rules](issue-7.md#cleanup-and-recovery) apply, including protection for ignored files. A removed checkout's branch remains available.

## Verification

Run the real Git repository tests and the Master-to-node protocol test with the .NET SDK used by this repository.

```sh
dotnet test --project tests/AgentGrid.Tests --treenode-filter "/*/*/(CandidateReviewTests|ComparisonTests|ConversationBranchTests|WireTests)/*"
```
