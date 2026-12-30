# Remote nodes

Open **Settings → General → Connections → Remote nodes** to add an existing WSL distribution or an SSH host. Each approval creates a separate AgentGrid profile under the target user's account. Remote paths, agents, Git and terminal processes belong to that computer. Use native absolute project paths such as `/home/dev/src/project`.

## Choose a lower-cost model for routine work

In **Settings → Nodes**, select a worker and set **Lower-cost alternative** to a model that costs less on your account. The default is **Off**. Check your provider’s rates when choosing. AgentGrid uses your designation and does not infer prices from model names or the reporting budget.

For example, the orchestrator can assign a known test command to the alternative model and leave diagnosis of a failure to the usual model. It opts in separately for each routine subtask with `"useLowerCostModel":true`. The plan cannot supply an arbitrary model ID. The scheduler still chooses among enabled nodes using the usual permissions, capacity and availability checks.

- The orchestrator itself keeps its selected model. Work without the flag, Ultracode workflows and retries after a counted worker failure use the normal model.
- AgentGrid checks the assigned installation’s catalog before starting. Missing or unrecognized choices keep the normal model. A replacement worker uses its own settings.
- The alternative keeps the selected reasoning effort if supported. Otherwise the provider chooses its default effort. The activity lane and usage history record the model requested for that run.
- Changing the primary model clears the alternative. Choose **Off** to disable switching for future tasks. Existing tasks keep their original settings.

## Set weekly availability

Open **Settings → Nodes**, select the agent, expand **Weekly availability** and enable **Only use this agent during weekly hours**. Choose the weekdays and set **From** and **To** using the displayed Master time zone. Existing Nodes are unrestricted by default. Configure each agent that shares a computer you want to keep idle. The schedule also applies to hosted providers.

For example, select Monday through Friday and set 18:00 to 07:00 for overnight work. Friday's window ends on Saturday at 07:00. Equal times allow a full day starting at the selected time. Adjacent full days run continuously. The Grid shows whether a scheduled agent is within its hours. Hover over the clock icon for details.

To keep a node available around the clock, select all seven days and set **From** and **To** to the same time. AgentGrid shows **Available all day, every day**. This schedule has no closing deadline, even when the clocks change.

The Master includes these settings in each new task. Update both the orchestrator and worker Nodes so they can enforce start deadlines even after a queue delay. A task already in progress retains its original schedule. The orchestrator sees the weekly hours, the remaining minutes and the closing time in UTC, or the next opening. It estimates each step including setup, tests and cleanup. AgentGrid reserves one extra minute for handoff, allows 15 minutes when the estimate is missing, and checks again before launching queued work. A 20-minute step at 06:45 needs a different Node if the window closes at 07:00. If no selected Node has enough time, the orchestrator gets a request to split or reconsider that step.

An orchestrator needs at least one minute left to start a turn. If its hours end, another eligible orchestrator can take over. When all are outside their hours, the task waits. Estimates cannot guarantee a finish time. AgentGrid lets an action already in progress finish to preserve work.

## Choose a Node for unpublished work

Hosted jobs can only see project files on GitHub. A new job needs a clean project matching the tip of a pushed branch. The orchestrator sees this restriction alongside the Node list and is instructed to use an eligible connected computer for local edits, untracked files, unpushed commits and changes from earlier sub-tasks. This also applies when the hosted provider is registered on the Master.

If no suitable computer is available, enable one or commit and push the work you want the job to see. AgentGrid does not publish changes to make a job eligible. If a job fails the project check, look for a reassignment in task activity before starting another copy.

## Choose a Node by operating system

The **Grid** shows computers with at least one enabled worker or orchestrator. Each Windows, Linux or macOS icon uses the Node’s readiness color. A cloud badge marks hosted execution. **Unknown** means the OS has not been confirmed. A WSL Node reports Linux even when the Master runs on Windows.

![Grid with local and cloud providers, operating systems and readiness](images/grid-platforms.png)

Use **Settings → Nodes** to enable a worker and **Settings → Orchestrators** to choose leaders. Disable both roles to remove a Node from the Grid. Its settings remain available. Enabled Nodes stay visible while offline or temporarily unavailable.

The orchestrator receives each selected worker’s OS and readiness. It can assign Windows desktop tests to a Windows Node and Xcode builds to a Mac. It still needs to check the project’s required tools and devices.

- A paired Node reports its own OS. A cloud job can run on a different OS from the computer that launches it.
- Codex Cloud uses a [Linux container](https://github.com/openai/codex-universal/blob/main/Dockerfile). Copilot defaults to Linux and can use a [Windows runner](https://docs.github.com/en/copilot/how-tos/copilot-on-github/customize-copilot/customize-cloud-agent/customize-the-agent-environment).
- For a Copilot cloud Node, set **Settings → Nodes → Expected runner OS** to match the repository’s runner. Choose **Unknown** when repositories use different runners. This preference guides assignments and does not reconfigure GitHub. The agent must confirm the actual cloud environment before OS-specific work.

The Node’s `status` command lists installed providers for diagnostics, including defaults for cloud jobs. Each Master controls which roles it enables.

## Before connecting

- On Windows, start the distribution once to finish its normal user setup. AgentGrid uses the default Linux account and WSL localhost forwarding. A custom networking configuration that disables localhost forwarding prevents pairing.
- For SSH, configure a trusted OpenSSH alias in `~/.ssh/config`. Verify the server fingerprint through a trusted channel and connect with OpenSSH first. AgentGrid requires a known key and never accepts a changed key. Keep the profile and its included files under your control. OpenSSH applies their settings, including proxies and any configured forwards.
- SSH targets need a POSIX shell, a writable home directory and permission to forward to the node's loopback port. Use an alias without additional forwards or custom remote commands. Discovery reads literal Host aliases and bounded Include files. It skips wildcard aliases and wildcard directory components. Enter an alias manually if discovery misses it.
- Use a compatible `agentgrid-node` on the target's noninteractive PATH, or select a trusted, standalone Linux or macOS executable for the target architecture. The file picker reads the file on the Master's computer. AgentGrid copies the selected bytes over the session and installs them in a fresh private directory under the target home. A framework-dependent apphost alone lacks its runtime and companion files.

## Pair and reconnect

1. Select the transport and target. Use **Refresh available names** after editing SSH configuration.
2. Review the executable and consent. Changing the target or executable clears consent.
3. Choose **Create profile and connect**. For SSH, use keys or the masked OpenSSH authentication prompt. AgentGrid stores the node's certificate fingerprint and pairing credentials. SSH passwords and key passphrases are never saved by the Master.
4. Choose **Paired remote nodes** to inspect the profile identifier and connection status. Use the normal project settings to map a folder on this host.

The foreground service listens on remote loopback. SSH binds a local loopback forwarding port. WSL uses its localhost integration. The Master pairs through that route using a single-use ticket and keeps the connection pinned to the forward. Network addresses advertised by the node cannot replace that route. Other computers do not automatically gain direct access to the listener.

The Master retries interrupted sessions with backoff and no interactive prompts. Choose **Reconnect selected node** if a password, key passphrase or refreshed credential is needed. A resumed profile must retain its ownership marker, node identity, certificate and paired Master. Restarting a service can interrupt active work, including terminals. A recovered connection does not revive an exited process.

## Permissions and removal

The managed home is `<ordinary AgentGrid home>/node/remote/<profile-id>` on the target. The identifier is the compact hexadecimal value shown in **Paired remote nodes**. The executable uploaded for that profile lives at `$HOME/.agentgrid-remote-<profile-id>/agentgrid-node`. Normal AgentGrid profiles and installed binaries are preserved.

To authorize a terminal, run the following as the node owner on the target. Substitute the managed home, the native project directory and the exact paired Master computer name. Use the uploaded executable's full path if needed.

```sh
export AGENTGRID_HOME="/absolute/path/to/managed/home"
agentgrid-node masters
agentgrid-node terminal allow --directory "/home/dev/src/project" --master "MY-MASTER"
agentgrid-node terminal revoke --directory "/home/dev/src/project" --master "MY-MASTER"
```

Removing the host in Master settings forgets its pairing here and stops only the managed session. Closing the Master also ends its foreground transports. Neither action uninstalls files. A cancelled or failed setup may leave a private directory. Review its identifier and contents on the target before deleting anything.

## Verification

The Remote test suites cover discovery, consent changes, invalid targets, authentication prompt handling, route pinning, profile ownership, TLS pairing, EOF shutdown and recovery. The explicit `LiveRemoteTests/ManagedTransport` test requires a disposable target, a trusted launch executable and a native Git repository on branch `remote-fixture`. Set `AGENTGRID_REMOTE_TARGET`, `AGENTGRID_REMOTE_BINARY` and `AGENTGRID_REMOTE_REPO` for that fixture. Windows uses WSL. The Unix test uses a loopback SSH fixture and additionally requires `AGENTGRID_REMOTE_STATE` pointing to its isolated ordinary AgentGrid home. It temporarily grants the paired Master access to that disposable checkout and writes a terminal result there.
