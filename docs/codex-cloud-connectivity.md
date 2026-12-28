# Using a Codex Cloud environment

## Send work to a hosted job

1. Sign in to the Codex CLI on the computer running the Master. Use a project with a Git remote accessible to the cloud environment.
2. Open **Settings → Computers → Add Codex Cloud node**. Paste the full environment ID, including the prefix before `~` when present. Use the display name, such as ReactiveDB, for the node name only.
3. Leave project edits unchecked for **ReadOnly**. Select **AutoEdit** only if the job may edit files and push a new branch without confirmation. Choose **Add node**.
4. Check **Settings → Nodes**. The new worker keeps your local Codex profile and orchestrator order intact. A green indicator confirms local readiness. The first job checks access to the cloud environment and can use cloud credits.

AgentGrid starts jobs through `codex exec --cloud --env` and resumes them through the local driver. ReadOnly instructs the hosted agent to avoid writes and pushes. Use repository permissions to enforce access independently.

This route needs no inbound port, Tailscale daemon or pairing code. The cloud job does not appear as a separate paired computer. Enable shared memory and cloud export only for approved tasks. The agent gets bounded context through the local node. The orchestrator retains the store.

## Pair a temporary computer through SSH

The **Use a cloud environment** wizard runs a node using Tailscale. A 403 during its protocol upgrade can prevent the node from reaching pairing even when ordinary HTTPS works. Public internet access and managed VPN access are separate controls. An HTTP preview is unsuitable for AgentGrid's native TLS connection.

If the environment administrator permits SSH local forwarding, an SSH profile can carry a single paired connection. [OpenAI documents SSH setup](https://learn.chatgpt.com/docs/environments/cloud-environments). Check the target runtime's forwarding policy. Enabling SSH alone does not confirm it. Do not publish the port or weaken the environment network policy.

1. Enable SSH before starting a fresh runtime. In the desktop app choose **Set up SSH** and create a profile. Use the generated profile name below.
2. In the runtime, choose a free high port on both computers. In a dedicated terminal with AgentGrid installed, run the following commands, keeping the last command running.

   ```sh
   agentgrid-node listen 127.0.0.1 48972
   agentgrid-node run
   ```

3. On the Master computer, open a terminal and leave the [SSH local forward](https://man.openbsd.org/ssh#L) running. Replace `PROFILE` with the actual profile name.

   ```sh
   ssh -N -o ExitOnForwardFailure=yes -L 127.0.0.1:48972:127.0.0.1:48972 PROFILE
   ```

4. In another terminal on the same runtime, under the same user and AgentGrid home, run `agentgrid-node pair 127.0.0.1`. Paste its full one-time line privately into **Settings → Computers** on the Master within ten minutes. Never post pairing codes in tickets, prompts or logs.
5. Confirm the Master shows the node online. An open local port alone does not prove the SSH server accepts forwarding. If SSH rejects the channel, stop and use the hosted job route or ask the administrator about permitted access.

This tunnel covers one Master-to-node connection. Other workers cannot use the Master's loopback address. A full mesh needs independently reachable peer addresses. Stopping SSH or suspending the runtime disconnects the node. A recreated runtime may require new pairing.

## Verification scope

A hosted Codex Cloud job completed a two-turn synthetic memory test. Independently, a Fedora test used OpenSSH local forwarding, a loopback-only AgentGrid node, a single-use ticket, pinned TLS and a Master client that reached the online state. SSH forwarding inside the hosted environment has not been verified.
