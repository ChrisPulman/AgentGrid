# Bots on a paired computer

In **Settings → Scheduled tasks → Manage bots**, select the computer that owns the checkout and agent account. Changing computers discards the editor draft. Open **New bot** and enter a name, persona and fixed task. Choose one Git project with a committed HEAD and one usable local installation. Check that the chosen account and model are appropriate before approval.

**Import a JSON definition** accepts up to 128 KiB of pasted JSON. For example:

```json
{
  "name": "Release notes",
  "persona": "Write for library maintainers. Quote commit IDs for each change.",
  "prompt": "Summarise the five most recent commits and flag any migration steps."
}
```

Preview copies text only. Read it carefully for instructions you do not trust. Imported tools, secrets, schedules, project paths, accounts and grants cannot enable actions. A successful preview clears existing choices. Choose the project, agent and access locally. **Review bot** shows the proposal. Approval stores the identity on the node. To change a definition, revoke it and approve a replacement.

## Access and timing

- ReadOnly is the default. Supervised can require an answer during a run. AutoEdit allows changes under the node's limits. Full access, cloud jobs and delegated workers are unavailable.
- ReactiveMemory is off by default. If enabled each invocation uses a separate task scope on the selected agent's node. The bot does not reuse the previous provider conversation.
- The paired Master that approves the bot owns it. A second Master paired to the same computer can copy its **caller ID** from **Bots and runs**. Verify the ID with its owner before granting access. Up to 32 additional callers can start the approved task by ID. They cannot supply instructions, read private history or change the schedule through this grant. Their separate permissions as paired Masters still apply.
- Manual runs require confirmation. An optional future start uses UTC in `yyyy-MM-dd HH:mm` format. Choose once, hourly, daily, weekdays or weekly. The node checks every five seconds even with the Master closed. A missed occurrence runs once when possible. A bot runs one task at a time. A failed scheduled start displays a problem and advances the schedule. Runs may consume provider credits.

## Inspect and take over

Choose **Refresh** to see current status, caller, start time and checkout. Each invocation uses a new sibling Git worktree from committed HEAD. Uncommitted changes in the source are excluded. Changes stay in that worktree until you review and integrate them. Git objects and refs are shared. These checks protect AgentGrid operations and do not sandbox the operating system, shell, provider account or repository credentials. Pair only trusted Masters.

**Take over** retires automation, removes callers and schedules and requests cancellation. Refresh until the task ends, then choose **Open checkout** to work on its files. **Revoke** also retires the identity and cancels active work. Neither operation undoes provider side effects. Loss of the owner's pairing retires the bot. Interrupted work is not automatically replayed.

The node retains up to 100 identities including retired bots, 200 history entries per identity and 4 MiB of registry data. Worktrees and branches remain on disk even after history expires. Review and clean them up with Git on the owning computer. Do not put secrets in prompts or persona text.
