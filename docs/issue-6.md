# Restore a task turn

AgentGrid retains up to 20 turn checkpoints per Git worktree. Stop the task, open its context menu and choose **Restore a turn…**. Pick a retained turn and review either its files or its conversation position.

## Setup

Install Git on the computer that leads the task and add its local project folder to AgentGrid. Checkpoints are captured automatically for local orchestrator turns in supported repositories. A task that moves to another computer does not gain access to the first computer's checkpoints.

Checkpoint bytes are stored under the worktree Git directory in `agentgrid-turns`. Keep that directory private with the same account permissions as the repository. Checkpoints can contain source files and conversation text. They are local recovery data and are never committed or pushed by this feature.

Capture supports regular tracked and unignored files with at most 1 MiB per file, 8 MiB per captured project and 2,000 files. Checkpoint conversation context is limited to 65,536 characters. Oversized context disables further checkpoints for that task rather than keeping a partial recovery position. Older checkpoints are removed when the count exceeds 20. The original conversation history remains retained by AgentGrid until the task is deleted. Capture refuses unsupported symbolic links, junctions, submodules and oversized projects rather than claiming their content can be recovered.

## Review and recover

Stop every task on the checkpoint host and close external tools that write to the project. In the task context menu, choose a completed turn under **Restore a turn…**.

**Review file restore** lists the files changed during that turn. Choose **Review one file…** to restore one path while leaving other changes alone. A checkpoint records filesystem differences during the turn, including edits made by other tools in that interval. Compare mixed edits in the same file manually before confirming recovery. Confirmation restores their exact bytes before the turn. AgentGrid checks every selected file against the completed turn baseline again after confirmation. If a file has changed, the whole selection is refused before any selected file is written. Unrelated files and the Git index are preserved. Binary files, additions and deletions are supported.

**Review conversation draft** displays the retained conversation context before preparing a new draft. Review and send that draft yourself. It starts a new provider session. The original task and all its retained messages remain available. Preparing a draft never rewinds a provider's private session or sends a prompt automatically.

External effects are excluded. Restoring files does not undo commits, pushes, deployments, API calls, emails, database writes, ignored files or provider sessions. Review those effects separately before continuing.

![Turn recovery review in the light theme](images/issue-6-review-light.png)

![Turn recovery review in the dark theme](images/issue-6-review-dark.png)

## Restart and disconnection

Checkpoint records remain on disk after AgentGrid restarts. Reconnect the original host with its original node identity, computer name and project path before reviewing recovery. A disconnected host cannot restore files. A different host, moved project folder, missing checkpoint or incomplete turn is refused. No restore falls back to another machine.

Explicit task deletion also purges that task's local checkpoint copies and any interrupted temporary backup files. A private folder index survives node restarts and eviction from the recent task list. A disconnected computer keeps its copies until it reconnects to a master that retains the deletion record. Saved deletion records are replayed after the master restarts. Reconnect the original paired host to complete cleanup. Removing its pairing or keeping it permanently offline prevents remote cleanup. File permission or disk errors must be resolved before a later reconnect can complete deletion. Moving checkpoint storage out of its recorded folder or making independent copies puts those copies outside automatic cleanup. This is ordinary file deletion and does not erase independent operating system backups.

An interrupted turn has no trustworthy completed file baseline and cannot be restored. Keep the current files, inspect Git changes and continue with a new task. If a disk or permission error interrupts a confirmed restore, the checkpoint remains retained. Inspect the project before retrying. Recovery refuses files whose bytes no longer match the completed baseline, so a partially restored selection may need manual review. Do not edit checkpoint records to bypass refusal.

After an intervening edit is detected, preserve or commit your work and compare it manually with the intended recovery. A Git discard is a separate action and is not used by checkpoint recovery.

## Platforms and accessibility

The same Avalonia menu and review dialog run on Windows, Linux and macOS. Windows junctions and Unix symbolic links are unsupported. Existing Unix permission bits are preserved when replacing an existing file. Other paths that are hard links keep their current bytes. Historical executable modes, file ownership, ACLs, alternate data streams and extended attributes are outside byte recovery. Use Git and platform backup tools to manage that metadata.

Menu entries expose their text as accessible names. Navigate the menu with arrow keys and Enter, then use Tab and Shift+Tab to move between the review buttons. Cancel receives the safe initial focus. The review text scrolls for large selections and uses the selected application theme. Automated headless tests cover accessible button names, Tab navigation and light and dark rendering. Native Linux and macOS verification must run on those platforms.
