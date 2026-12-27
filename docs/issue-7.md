# Branch a conversation

Open a conversation and choose **Branch conversation**. Select a source request, write an independent prompt and choose **Start branch**. The new task receives visible requests and answers through that turn, capped at about 40,000 characters. Later turns, reasoning, approvals, attachments and provider session identifiers are not copied. Source tasks can keep running.

The new conversation has its own task identity, queue and approval questions. A **Branched from** link opens the original conversation. Deleting the source does not delete the experiment. The link remains identifiable when the source has been removed.

## Setup and files

Use an updated AgentGrid master and host with Git installed. Existing host permission limits still apply. A read-only host refuses worktree creation and cleanup. Pair only trusted computers and keep the normal agent approval policy for your experiment.

Select **Use a separate Git worktree** to isolate file changes. Enter an absolute path to a new folder on the source task's host. The folder must not exist and must be outside the source checkout. AgentGrid creates an `agentgrid/branch-` branch with a unique identifier and checks out the current committed HEAD. This does not restore the files as they were at the selected conversation turn. Commit any source changes that the experiment needs first. Uncommitted source edits stay in the original folder.

The resulting conversation shows the complete experimental folder path. Its project appears separately as an experiment. The original project remains available. Without a worktree, tasks use the original project folders and can affect each other's files.

![Branch form in the light theme](images/issue-7-branch-Light.png)

![Branch form in the dark theme](images/issue-7-branch-Dark.png)

## Keyboard and platforms

Tab to **Branch conversation** and press Enter. The form focuses the source turn selector. Use the arrow keys to choose a turn, then Tab to the independent prompt, worktree checkbox, folder and start or cancel buttons. Space toggles the checkbox. Controls have accessible names and follow the selected light or dark theme.

Windows paths can look like `C:\Experiments\example`. Linux paths can look like `/home/user/experiments/example`. macOS paths can look like `/Users/user/experiments/example`. Paths refer to the source task's host, even when the master uses another operating system. Git must support `worktree` and `rev-parse --path-format=absolute`. Choose a writable folder with enough free space. Case sensitivity and path length limits follow the host filesystem.

The headless TUnit UI tests use the same Avalonia controls on all three platforms. Local screenshots and checks were produced on Windows. Linux and macOS keyboard and rendering checks still require running those tests on their native runners.

## Cleanup and recovery

Stop every task using the experimental project and empty their queues before choosing **Clean up worktree**. Cleanup refuses modified, staged, untracked and ignored files. Commit useful work or move generated and ignored files to a safe place, then retry. Git worktree locks and branch changes also prevent cleanup. Task deletion and project removal leave files intact.

Cleanup removes the unchanged checkout and retains the Git branch and its commits. Review or merge that branch with the normal project Git tools. You can restore a removed checkout with `git worktree add <new-folder> <retained-branch>`. Do not force-remove a checkout containing work you need.

A disconnected host leaves the draft editable. The error reports the requested folder and branch when worktree confirmation is lost. Inspect them before retrying. When creation was confirmed but task delivery failed, the experiment project stays available so that you can open it and start a new task. Inspect `git worktree list` on the source repository before retrying with a different target. Interrupted Git operations can leave a registered folder or branch. Inspect them and preserve their files before doing any manual cleanup.

Conversation context and detailed source metadata live in the master's protected settings file. Host task summaries also retain the source turn identifier so a different master can show the relationship. Keep the master settings when moving to another computer if you need the original title and worktree cleanup controls. If settings are lost, inspect the experiment project folder and Git worktree list to recover manually.

If the source conversation was deleted, its link explains that it is unavailable. The independent conversation and worktree remain usable. If a host runs an older AgentGrid version, the master refuses to treat an unconfirmed worktree operation as success. Update that host before retrying.
