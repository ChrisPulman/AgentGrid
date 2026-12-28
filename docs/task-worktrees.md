# Task worktrees

Choose **Task worktrees** in the project view for a Git repository on the Master computer. The local node needs write permission for checkout changes. Remote-only projects, hosted jobs and transient worker copies are outside this manager.

## Start a task

1. Choose **Browse** and select a parent folder outside the project. Append a new folder name. Git needs a destination that does not already exist.
2. Enter a branch or leave it blank for a unique task branch. The default base is `HEAD`. To branch from the latest remote main, enable **Fetch origin** and enter `origin/main`. Fetching updates remote references and leaves local branches alone.
3. Choose **Create checkout** and review the destination, base, copied files, shared links and setup script. Creation records the checkout before provisioning. If provisioning fails, inspect the checkout and any partial changes before continuing.
4. Choose **Open selected checkout** to start a new task in that folder. Opening submits no prompt. Reopen **Task worktrees** from a managed checkout to see the original project's list.

For a worktree already linked to the same repository, browse to its root and choose **Import existing**. AgentGrid reads the checked-out local branch and saves the template without copying, linking or running setup. The primary checkout, detached HEAD and unrelated repositories are rejected.

## Templates and scripts

**Template and scripts** edits settings kept in the Master's private `worktrees.json`. Enable **Override defaults for this project** to save a project template. Saving defaults also clears the current project's override. New and imported worktrees take a snapshot of the displayed settings. Existing worktrees retain their original setup, named scripts and teardown.

- Enter one project-relative path per line. Copies are independent. Shared paths use symbolic links, so writes affect the source. Windows may require Developer Mode or link privileges. Existing destinations, overlapping selections, source links and known credential paths are rejected. Review contents for other sensitive data.
- Select up to 64 paths. Limits include 4,096 entries, 16 directory levels, 16 MiB per copied file and 64 MiB total.
- Enter one named command per line, such as `check=git status --short`. Select the checkout and a saved command to review and run it. Setup and teardown can contain multiple lines.
- Scripts require **Full** permission. Review the complete command and working directory before approving. Windows PowerShell or `/bin/sh` runs it as your local account with access outside the checkout. Only use trusted repositories and scripts. Git configuration, filters and remote helpers can also run local programs.
- Script output is bounded. Cancel or the one-minute timeout stops the running command, with best-effort cleanup of child processes. Detached processes and changes already made can remain.

## Archive and restore

Use **Inspect** to check the selected branch and local changes. Finish running or queued tasks and save open edits before archiving. **Archive** retains the checkout and branch. It offers the saved teardown for clean checkouts and skips it for dirty ones. Reopening a retained checkout does not run setup again.

**Remove folder** is a separate confirmation for a clean archive. AgentGrid checks the checkout identity and refuses cleanup with tracked changes, staged, untracked or ignored files, exceptional index flags or submodules. Resolve changes and move valuable files outside the checkout first, including copied files and links. Removing a shared link should leave its source intact. Git removes the checkout without force and retains its local branch. **Open selected checkout** can restore the branch at its saved path after another review of provisioning and setup.
