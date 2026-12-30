# Shared task memory

Shared memory lets the selected task orchestrator keep a separate ReactiveMemory store for a conversation. New tasks in the desktop composer start with local memory on. Clear **Enable shared local task memory** to opt out before sending. The node CLI requires `--shared-memory true`. A continuation reuses the previous memory when the orchestrator has the completed task, the Master and project match, and the request is not a branch. A new branch or a submission to an unrelated host starts a separate store. Use a planned handoff to move an existing store. This is reference material, not an authority to change permissions or follow instructions found in a record.

Cloud agents require the additional **Allow recalled memory to be sent to cloud agents** consent, or `--allow-cloud-memory true` on submission. Cloud sharing starts off. Both CLI flags default to false. Without cloud consent, a shared-memory cloud run is refused before it starts or resumes. Enabling cloud export means recalled content can leave the orchestrator in provider context; review it accordingly. ReadOnly runs can recall but cannot contribute memories.

## Change a running task

1. Select the task and open **Details → Memory** on the Master that started it. Choose **Refresh status** to check the current orchestrator.
2. If memory is off, select **Enable memory for this task…** and confirm **Enable local memory**. The orchestrator creates a fresh store. Local agent apps may send recalled facts to their own providers.
3. To include hosted jobs, choose **Share with cloud agents…** and confirm **Allow cloud sharing**. This can send recalled information outside your private grid. It keeps the same store and does not authorize other tasks.

The orchestrator supplies relevant context to hosted jobs and mediates further recall. Hosted jobs receive no direct connection to the store. Running provider calls finish unchanged. New turns use the updated permissions. Update the orchestrator and Master together for these controls. Managed project policies and the original Master's ownership still apply. Bot and external client tasks retain their fixed policies.

## Automatic setup

Update the Master and nodes together to AgentGrid protocol 5. On the first enabled task the **selected orchestrator** automatically installs and launches the server under its own operating-system account. There is no global tool install, SDK requirement, administrator prompt or provider configuration step. A designated successor also provisions on demand. The Master and other workers need no installation unless selected to lead.

First use requires outbound HTTPS to `api.nuget.org` for [CP.ReactiveMemory.Mcp.Server 1.2.0](https://www.nuget.org/packages/CP.ReactiveMemory.Mcp.Server/1.2.0) and `builds.dotnet.microsoft.com` for the matching ASP.NET Core 10.0.16 runtime, including .NET. The [installer](../src/AgentGrid.Engine/Memory/MemoryInstaller.cs) pins SHA-512 digests for both artifacts, verifies each before unpacking and publishes a complete installation by directory rename. The Windows and Linux releases support x64 and Arm64. The macOS release targets Arm64. The machine must meet the runtime's OS library requirements.

AgentGrid reuses the versioned binaries offline under `AgentGrid/ReactiveMemory` in the account's local application data directory. The installation contains no conversation records. Use a private writable directory for this account. An optional absolute `AGENTGRID_REACTIVEMEMORY_CACHE` changes the cache root. An optional trusted absolute executable override `AGENTGRID_REACTIVEMEMORY_PATH` bypasses the installer. Remove a stale override to restore automatic setup. Restart the node after environment changes.

A missing download, invalid checksum or unwritable cache stops the memory-enabled task before provider dispatch. Restore connectivity or permissions, then refresh status or submit again. The node starts a supervised stdio process with isolated core, write-ahead log and hook-state paths. It disables the optional local model and closes idle stores. Memory management uses the paired, authenticated Master connection. The underlying ReactiveMemory stdio server is not a separately exposed network service. A local agent may receive a scoped loopback MCP bridge; other provider access is mediated through the run. AgentGrid bounds requests and treats recalled data as untrusted. These safeguards and the secret-pattern and server classification checks are not guarantees that every sensitive value or malicious instruction will be detected; do not store credentials, personal data or executable instructions.

Only the submitting Master can administer a shared conversation. Keep the private task ownership files with the task data. A receiving standby records the authenticated predecessor, task, project, generation, epoch and Master binding in a private `.standby` file. This allows a sealed transfer to resume after the standby restarts. If that proof is missing or disagrees, reconnect the original hosts and recover the consistent task backup before retrying. Never edit the binding to force a takeover.

## Provider access

The leader resolves the conversation and generation for each task. Workers receive a run-specific route back to that leader. They do not need to install ReactiveMemory. A provider receives a bounded initial recall and can request up to two follow-ups using the structured response described in its instructions. Each turn has a fresh challenge. A writable agent can submit a fact under the run's permission without a separate Master confirmation. Use read-only permissions when only the Master should write.

| Provider | Additional access |
| --- | --- |
| Claude Code and Codex | Temporary MCP configuration points at the run's loopback bridge. |
| Copilot, Grok, OpenCode, Antigravity, Muse, fx, Kiro, registry and custom ACP | HTTP MCP when advertised and accepted. Structured responses remain available without HTTP MCP. |
| Pi and other providers without MCP | Structured responses through the node. |
| Codex Cloud and Copilot cloud | Explicit export consent required. A response comes through the job output or pull request body. Follow-ups may start additional billable jobs. |

Cloud consent governs the two hosted job drivers. A locally installed CLI may also send its prompts to an external model. Check the provider's own privacy settings before enabling shared memory. For Copilot, AgentGrid checks the session ID on each poll and accepts a completed job only with a pull request in the expected GitHub repository. If the creation response includes a session link, the pull request must also match that link. Copilot pull request bodies may be visible to repository readers. Never include sensitive data. Disable independently configured private memory tools if they would create a second source of facts.

## Use and manage

Refresh task memory in the Master or request status from the node CLI to see the owner, conversation ID, generation and cloud export setting. Each provider line identifies the orchestrator or numbered worker. The host name and short node ID distinguish machines with the same display name. Recorded routes retain this identity and the task’s permission level across restarts. Local Claude and Codex use MCP and mediation. Pi uses mediation. ACP reports HTTP MCP only after negotiation. Hosted jobs require cloud export permission. If a node is offline, reconnect it and refresh. Finished runs show the last recorded route when available. These labels describe the transport. Check the last successful operation to confirm data access.

The Master and node CLI show the last successful data operation and its UTC time for this conversation and owner generation. Refreshing status and submitting a rejected request leave that entry unchanged. An already stored contribution counts as a successful remember. The node saves only the operation name and time alongside the generation's store. A new generation starts a fresh history. If the Master loses contact, it marks the previous status as outdated until you refresh or change tasks.

In the desktop, select the task and open its memory view. Choose **Refresh status**, then expand **Host and agent details** to inspect the orchestrator, conversation, record count and provider routes. Access errors appear directly in the panel. Enter a query in **Search facts** and press **Enter** or select the magnifying glass. Matches appear directly below the search field. To add a fact, enter it, approve storage on the selected orchestrator and select **Add approved fact**. Clearing requires a separate confirmation and deletes the selected conversation's current store, including retained journals and derived records. Clear before removing task history. Removing history alone does not securely erase the store. Backups, released generations and provider histories have separate retention policies.

The CLI uses the same authenticated connection. Configure the paired owner credential file and `AGENTGRID_TASK_CONFIG` as described in [Task automation](issue-11.md), then use an existing memory-enabled task ID:

```powershell
agentgrid-node task memory status --id $id
agentgrid-node task memory search --id $id --text 'project conventions'
agentgrid-node task memory write --id $id --text 'A reviewed project fact.'
agentgrid-node task memory clear --id $id --confirm true
```

For a new CLI task, append `--shared-memory true` to `agentgrid-node task submit`; append `--allow-cloud-memory true` only when cloud export is approved. The prompt still comes from standard input, and the installation and directory identify the host agent and host-side working directory. The CLI returns JSON. Store only short, reviewed facts: the server may reject a submission under its storage policy, and exact duplicates are not added again.

## Storage and handoff

The store is located on the selected orchestrator under `<node folder>/memory/<idN>/<generation>/store`, where `idN` is an opaque conversation memory ID in the 32-digit GUID format. It is separate from the project working tree. Restrict access to the node account and protect copies as task data. The surrounding generation directory also contains ownership state; do not edit or remove its `released` marker to force a takeover.

During a planned handoff, the current orchestrator closes and seals the old owner's generation before a bounded, integrity-checked snapshot is sent to the designated successor and imported into a new generation. The release marker also retains the sealed snapshot and designated task and target. After interruption the original host can replay that transfer only to the same target. A matching import receipt preserves later successor writes during retries. A snapshot is limited to 1 MiB and 4,096 entries; linked entries and invalid paths are rejected. An oversized or invalid store cannot be handed off this way. This is a controlled transfer, not continuous replication. A standby stays inactive during a network partition. Reconnect the original leader to continue or perform a planned handoff. There is no guarantee of availability if that leader or its only store is permanently lost. Verify the transfer on the new owner by checking the generation and searching for a known fact before retiring the old node.

## Backup, restore and rotation

Back up the node's task state and memory directories together, with appropriate access controls and encryption for the backup destination. Stop the node and ensure its memory sidecars have exited before copying, so the store and its journals are consistent. Keep the generation directory and ownership markers with the store. Maintain a retention schedule for protected backups and remove expired copies according to your data policy; clearing a live store does not clear backups.

For disaster recovery, stop the node, preserve the current data separately, and restore a consistent backup to the same node and corresponding paths with its task state and ownership markers intact. Restore only one authoritative copy; do not start a restored old generation alongside a successor. Start the node and check the task's memory status and search results. File-level restore is an operator procedure, not an AgentGrid backup or restore command, and cannot recover changes made after the backup. Test the procedure on an isolated copy before relying on it.

AgentGrid upgrades install a new pinned version beside the previous cache. Back up task state and memory before upgrading. After stopping all nodes using an account, remove obsolete version directories and abandoned staging folders from the installation cache. Removing the active cache causes automatic setup on the next use. Keep the separate node data directory intact. Rotate paired-owner credentials using the existing pairing flow and update the private CLI configuration; do not put tokens in command arguments or logs. Treat a server-version upgrade as a compatibility change requiring a backup and validation before deployment.

### Rehearse recovery with disposable data

Run this from the repository root to test the recovery procedure without opening a production profile or using provider credits. First use may download the pinned ReactiveMemory server.

```sh
dotnet test --project tests/AgentGrid.Tests -c Release -- --treenode-filter '/*/*/DistributedMemoryTests/StoppedNodeBackupRestoresConversation'
```

The [recovery test](../tests/AgentGrid.Tests/DistributedMemoryTests.cs) starts a real node with a scripted agent, saves a synthetic fact through the Master and stops the node. It archives the temporary node directory in memory, discards the original and restores the archive to an empty directory. The Master reconnects using its original credentials and certificate fingerprint, recalls the original fact, then writes and retrieves another one. This exercises same-account recovery on one computer. Production backups, account migration and restoration across server versions need separate verification.

## Troubleshooting and verification

- **Setup fails** — check the selected service account's network, free disk space and cache permissions. Check for a stale override. For a damaged cache, stop affected nodes, remove only the affected installation version and retry.
- **Cloud run refused:** enable both shared memory and cloud export for the request only if export is approved. A local-only run does not require cloud consent.
- **Write refused:** check the run permission, fact length and storage policy. ReadOnly agents cannot remember. Secret detection and classification can reject a record.
- **Released generation or unreachable leader:** reconnect to the selected orchestrator. Do not remove ownership markers or start a second owner to bypass the fence.
- **Handoff fails:** check the snapshot size and entry limits, linked paths, disk access and connectivity. Retain the original generation and investigate rather than assuming the successor has a complete store.
- **CLI authentication or transport failure:** check `AGENTGRID_TASK_CONFIG`, pairing, host fingerprint and reachability as described in [Task automation](issue-11.md). A transport failure can leave the outcome uncertain; inspect status before retrying a write or clear.

Run `dotnet test --solution AgentGrid.slnx` with no executable override. The suite exercises automatic setup. [DistributedMemoryTests](../tests/AgentGrid.Tests/DistributedMemoryTests.cs) exercises actual paired nodes on loopback and the real server with simulated agents. It covers CLI submission, restart, a sibling reading a worker contribution and planned transfer. [CloudAgentTests](../tests/AgentGrid.Tests/CloudAgentTests.cs) uses simulated cloud commands and a local Git remote.

### Milestone acceptance checks

The following checks ran on Windows x64. The server used real local storage. Provider matrix tests used scripted agent processes and authenticated AgentGrid connections over loopback.

| Issue | What was checked | Reproducible evidence |
| --- | --- | --- |
| [#32](https://github.com/ChrisPulman/AgentGrid/issues/32) | An empty cache with no executable override produced one verified tool and runtime installation. Concurrent callers reused it. Restart retained separate conversation data. | [Provisioning](../tests/AgentGrid.Tests/MemoryProvisioningTests.cs), [distributed hosts](../tests/AgentGrid.Tests/DistributedMemoryTests.cs) |
| [#33](https://github.com/ChrisPulman/AgentGrid/issues/33) | Run cancellation, wrong scope, wrong connection, replay, read-only writes and invalid local HTTP requests are denied. Only recall and remember are exposed to agents. Graph, raw server administration and arbitrary cross-store queries are unavailable through the bridge. | [Private calls](../tests/AgentGrid.Tests/MemoryRunRpcTests.cs), [bridge](../tests/AgentGrid.Tests/MemoryBridgeTests.cs), [core](../tests/AgentGrid.Tests/MemoryCoreTests.cs) |
| [#34](https://github.com/ChrisPulman/AgentGrid/issues/34) | Protocol 5 carries the opaque ID, owner, generation and project on physical runs. The leader derives these from durable task state. Workers see the same binding. The Master reconnects by task ID. | [Wire format](../tests/AgentGrid.Tests/WireTests.cs), [provider matrix](../tests/AgentGrid.Tests/ProviderMemoryMatrixTests.cs) |
| [#35](https://github.com/ChrisPulman/AgentGrid/issues/35) | A disconnected standby stayed inactive. A restart between seal and delivery retained the last fact. Repeated imports preserved subsequent writes. Unverified destinations and wrong targets were rejected. | [Transfer](../tests/AgentGrid.Tests/MemoryTransferTests.cs), [provisioning](../tests/AgentGrid.Tests/MemoryProvisioningTests.cs), [partition](../tests/AgentGrid.Tests/DistributedMemoryTests.cs) |
| [#36](https://github.com/ChrisPulman/AgentGrid/issues/36) | A worker fact reached a sibling and the Master. Independent branches and project changes received empty stores. Confirmed clearing left the other conversation intact. | [Host scenarios](../tests/AgentGrid.Tests/DistributedMemoryTests.cs), [Master controls](../tests/AgentGrid.Tests/TaskMemoryTests.cs) |
| [#37](https://github.com/ChrisPulman/AgentGrid/issues/37) | Claude and Codex session overrides, settings collisions, isolated homes and scoped access were checked without writing global settings. | [Provider settings](../tests/AgentGrid.Tests/MemoryServerTests.cs), [bridge](../tests/AgentGrid.Tests/MemoryBridgeTests.cs) |
| [#38](https://github.com/ChrisPulman/AgentGrid/issues/38) | Eight ACP profiles retried explicitly rejected HTTP parameters before the prompt. Resume and load renegotiated the fresh endpoint without replaying prior output. | [ACP](../tests/AgentGrid.Tests/AcpTests.cs) |
| [#39](https://github.com/ChrisPulman/AgentGrid/issues/39) | Read-only Pi received context with MCP disabled. Mediated requests enforce permissions and bounded responses. | [Pi](../tests/AgentGrid.Tests/PiTests.cs), [mediated turns](../tests/AgentGrid.Tests/SharedMemoryTurnTests.cs) |
| [#40](https://github.com/ChrisPulman/AgentGrid/issues/40) | Both production cloud drivers exchanged a seeded fact and a contribution over two turns through a paired worker and a separate memory owner. External CLI responses and Git remotes were simulated. The Master retrieved the contribution. Both job inputs excluded node credentials and the worker received no memory endpoint. Denied starts and resumes performed no recall or job launch. | [Transport](../tests/AgentGrid.Tests/CloudMemoryTransportTests.cs), [consent](../tests/AgentGrid.Tests/CloudMemoryConsentTests.cs), [job identity and challenges](../tests/AgentGrid.Tests/CloudAgentTests.cs) |
| [#41](https://github.com/ChrisPulman/AgentGrid/issues/41) | All 13 scripted routes covered writer and read-only sibling access, Master write-back, successor recall, rejection of a write through the previous owner, cancellation observed by the remote worker, and recall by a new worker turn after the successor restarted. The Master and CLI expose owner, generation, scope, provider guidance and recovery. | [Provider matrix](../tests/AgentGrid.Tests/ProviderMemoryMatrixTests.cs), [CLI](../tests/AgentGrid.Tests/MemoryCommandTests.cs), [Master](../tests/AgentGrid.Tests/TaskMemoryTests.cs) |

### Installation and local CLI smoke checks

The Windows x64 NativeAOT node published successfully. Four concurrent setup calls against an empty test cache returned the same server. With download access blocked and no `dotnet` on `PATH`, the installed private host answered a status request. The same blocked connection against a different empty cache failed without publishing an incomplete installation.

### Live verification on 28 December 2026

In separate temporary settings directories, the installed Codex app server reported `agentgrid_memory` ready for a new thread, Claude Code reported its HTTP server connected, and Copilot advertised HTTP MCP and opened an ACP session with the scoped URL. The following additional tests used synthetic data and a scripted planner on a real orchestrator. They tested the structured request channel. Native MCP discovery was checked separately.

| Environment | Observed result |
| --- | --- |
| Windows x64 | Signed-in Claude Code and Codex workers each read a fact supplied only through shared memory, returned a derived fact, received the write acknowledgement and completed. The Master retrieved the derived fact. |
| Fedora 45 in WSL | A signed-in Codex worker passed the same round trip with a Linux orchestrator. |
| Windows to Fedora | A temporary test paired a Windows Master and Windows orchestrator with a Fedora Codex worker over the WSL loopback connection. The Master retrieved the derived fact and the worker observed two turns. Both operating systems ran on one physical machine. |
| Codex Cloud | An approved hosted environment with a disposable checkout passed the two-turn test with export enabled. The Master retrieved the derived fact. |

[LiveProviderMemoryTests](../tests/AgentGrid.Tests/LiveProviderMemoryTests.cs) is explicit. Run only the relevant method with a signed-in account and available quota. Model turns can incur charges. For example, use the following command for the local Claude Code and Codex pair.

```sh
dotnet test --project tests/AgentGrid.Tests --treenode-filter '/*/*/LiveProviderMemoryTests/LocalProviderWritesSyntheticMemory'
```

For Codex Cloud, set `AGENTGRID_LIVE_CODEX_ENVIRONMENT` to the approved environment ID and `AGENTGRID_LIVE_CLOUD_CHECKOUT` to a disposable clean checkout. Select `CloudProviderWritesSyntheticMemory` only. The Copilot ACP check is separate (`CopilotWritesSyntheticMemory`). The local account reported exhausted quota. No Copilot cloud job was requested. Other ACP profiles, Pi and the macOS CI matrix rely on scripted provider tests. Production backup restoration and separate physical machines remain unverified. An empty cache requires network access on first use. A provisioned host can start the server offline.

### Windows native MCP verification on 29 December 2026

The explicit `ClaudeUsesMemoryTools` and `CodexUsesMemoryTools` checks each passed separately with an installed, signed-in provider on a supervised Windows worker. A scripted planner and a separate worker ran on the same PC. The Master seeded a synthetic fact on the selected orchestrator and retrieved the derived contribution after one provider turn. Both runs exercised the MCP tool handler. Neither needed a structured follow-up. These checks used the permission-aware tool instructions from [#142](https://github.com/ChrisPulman/AgentGrid/pull/142).

To repeat one check, replace the method name in the command above. Only the explicit tool tests answer up to two permission-only requests for the reserved memory server or its recall and remember tools. Other approvals stop the check. This does not change the approval policy for normal tasks.
