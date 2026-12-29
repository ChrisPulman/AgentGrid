# Remote nodes

Open **Settings → General → Connections → Remote nodes** to add an existing WSL distribution or an SSH host. Each approval creates a separate AgentGrid profile under the target user's account. Remote paths, agents, Git and terminal processes belong to that computer. Use native absolute project paths such as `/home/dev/src/project`.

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
