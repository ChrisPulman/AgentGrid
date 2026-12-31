# Branch a conversation

## Switch provider in place

After the current turn finishes, choose **Switch provider**. Select a ready orchestrator and account, then choose the model for this turn. When the same installation still owns a native session and the memory permissions match, AgentGrid offers to resume it. Shared task memory and cloud recall are separate opt-ins for each switch. Changing either permission starts a new provider session with a reviewed handoff. A change of provider or account starts a separate provider session within the current AgentGrid conversation. Review the text, add an optional summary or text file and choose **Send follow-up**. The source conversation remains in the Master. This operation does not require a native fork.

The Master checks the task ID, current transcript, session identity, pending approvals, queue and destination availability again on submission. If the review is stale, reopen the form. When the destination disconnects before submission the draft stays editable. After submission a provider error is shown on the new turn. Earlier turns remain available for review or branching. The selected account's configured permissions apply. A per-turn model selection leaves its stored default unchanged.

The handoff uses the Master's retained visible requests, steering and answers, independent of provider-side context compaction. If the Master never saw earlier messages it cannot recover them from a compacted session. The review includes a notice when older text is removed to make room. Text files are copied into the reviewed handoff, while earlier binary attachments and provider-native control messages are omitted. Review the destination and all visible text before sending. Credential filtering is pattern based.

### Verify a handoff after compaction

The optional live test requires signed-in local Codex and Claude installations. It uses a disposable Master profile and repository. It sends synthetic words to both providers and can incur charges for three turns and one compaction. The providers may retain those conversations.

```sh
dotnet test --project tests/AgentGrid.Tests --treenode-filter "/*/*/LiveHandoffTests/SwitchAfterCodexCompaction"
```

The test closes the first Master instance, requests compaction of its new Codex thread and waits for the completed compaction item and matching successful turn. It reopens the saved conversation in a fresh Master instance, checks native recall in Codex, then checks that Claude receives both the original word and a second word added to the reviewed summary. The node stays online throughout.

## Start an independent branch

**Shared task memory** starts on for each new branch, including branches in separate Git worktrees. The orchestrator creates an empty store for the branch. The reviewed conversation history is sent separately. Clear the checkbox to work without a memory store.

**Allow cloud recall** starts off every time you open the form, even if the source conversation allowed it. Enable it only if the orchestrator may send recalled facts to cloud agents. Turning off shared memory also clears cloud recall. Your choices apply to the branch and leave the source conversation unchanged.

Open a conversation and choose **Branch conversation**. Select a source request, write an independent prompt and choose **Start branch**. The new task receives visible requests, user steering messages and answers through that turn, capped at 40,000 characters including omission notices. Later turns, reasoning, approvals, original attachments and provider session identifiers are not copied. Source tasks can keep running.

Choose a ready agent profile to pin the branch to one provider, model and account, or leave the field empty to use the ranked orchestrators. Choosing a different model applies only to this branch and uses that model’s default effort. A worktree requires a destination on the source host. Review the exact handoff before sending. The history is frozen until you change the source turn or reopen the form. You can add a summary of up to 4,000 characters and one UTF-8 .txt, .md or .csv file up to 12 KB. The preview uses a snapshot of the file. The oldest history is dropped first to fit the summary and file. Reopening the form clears these additions. The filter removes messages with recognized credential patterns. Review the remaining text for sensitive details.

An ordinary follow-up on the same node can reuse its session. An independent branch starts a fresh provider session so the original transcript remains separate. Prior attachments are omitted. This view does not generate a new summary of older context.

The new conversation has its own task identity, queue and approval questions. A **Branched from** link opens the original conversation. Deleting the source does not delete the experiment. The link remains identifiable when the source has been removed.

## Setup and files

Use an updated AgentGrid master and host with Git installed. Existing host permission limits still apply. A read-only host refuses worktree creation and cleanup. Pair only trusted computers and keep the normal agent approval policy for your experiment.

Select **Use a separate Git worktree** to isolate file changes. Enter an absolute path to a new folder on the source task's host. The folder must not exist and must be outside the source checkout. AgentGrid creates an `agentgrid/branch-` branch with a unique identifier and checks out the current committed HEAD. This does not restore the files as they were at the selected conversation turn. Commit any source changes that the experiment needs first. Uncommitted source edits stay in the original folder.

The resulting conversation shows the complete experimental folder path. Its project appears separately as an experiment. The original project remains available. Without a worktree, tasks use the original project folders and can affect each other's files.

![Branch form in the light theme](images/issue-7-branch-Light.png)

![Branch form in the dark theme](images/issue-7-branch-Dark.png)

## Keyboard and platforms

Tab to **Branch conversation** and press Enter. Use the arrow keys to choose a source turn. Tab through the destination, memory options and handoff preview to the prompt, worktree options and start or cancel buttons. Space toggles a checkbox. The form scrolls as focus moves, with the action buttons kept in view.

Windows paths can look like `C:\Experiments\example`. Linux paths can look like `/home/user/experiments/example`. macOS paths can look like `/Users/user/experiments/example`. Paths refer to the source task's host, even when the master uses another operating system. Git must support `worktree` and `rev-parse --path-format=absolute`. Choose a writable folder with enough free space. Case sensitivity and path length limits follow the host filesystem.

The headless TUnit UI tests use the same Avalonia controls on all three platforms. Local screenshots and checks were produced on Windows. Linux and macOS keyboard and rendering checks still require running those tests on their native runners.

## Cleanup and recovery

Stop every task using the experimental project and empty their queues before choosing **Clean up worktree**. Cleanup refuses modified, staged, untracked and ignored files. Commit useful work or move generated and ignored files to a safe place, then retry. Git worktree locks and branch changes also prevent cleanup. Task deletion and project removal leave files intact.

Cleanup removes the unchanged checkout and retains the Git branch and its commits. Review or merge that branch with the normal project Git tools. You can restore a removed checkout with `git worktree add <new-folder> <retained-branch>`. Do not force-remove a checkout containing work you need.

A disconnected host leaves the draft editable. The error reports the requested folder and branch when worktree confirmation is lost. Inspect them before retrying. When creation was confirmed but task delivery failed, the experiment project stays available so that you can open it and start a new task. Inspect `git worktree list` on the source repository before retrying with a different target. Interrupted Git operations can leave a registered folder or branch. Inspect them and preserve their files before doing any manual cleanup.

Conversation context and detailed source metadata live in the master's protected settings file. Host task summaries also retain the source turn identifier so a different master can show the relationship. Keep the master settings when moving to another computer if you need the original title and worktree cleanup controls. If settings are lost, inspect the experiment project folder and Git worktree list to recover manually.

If the source conversation was deleted, its link explains that it is unavailable. The independent conversation and worktree remain usable. If a host runs an older AgentGrid version, the master refuses to treat an unconfirmed worktree operation as success. Update that host before retrying.
