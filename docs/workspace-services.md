# Workspace services

Workspace services connect an owner-approved TCP listener on a node to a loopback port on the Master's computer. Register the exact workspace and port on the node before opening a forward in the Master.

```sh
agentgrid-node service allow --directory "/home/dev/project" --port 3000 --master "MY-MASTER"
agentgrid-node service list --directory "/home/dev/project" --master "MY-MASTER"
agentgrid-node service revoke --directory "/home/dev/project" --port 3000 --master "MY-MASTER"
```

Omit `--master` to select the Master running as the same local user. A named Master must already be paired and its name must identify one account. The grant is specific to its current credential, the exact existing workspace and the selected port. It does not authorize a parent directory, child directory or another Master.

Registration associates a service with a workspace through the owner's approval. AgentGrid does not infer a process's working directory from its listening socket. The list uses the operating system's listener inventory and includes only registered ports currently listening on IPv4 loopback or an IPv4 wildcard interface. Forwarded traffic always targets `127.0.0.1` on the node. Services listening only on IPv6 or another loopback address are excluded.

The owner controls which local service is exposed through a grant. A replacement process on the same registered port inherits that route until the owner revokes it. Stop or revoke sensitive services when they are no longer needed. Changing or removing a paired Master invalidates its grant. Missing, linked or unreadable workspace paths and damaged consent files deny access.

In the Master, open the project and choose **Workspace services** beside **Preview local web page**. Select the node and workspace, refresh the service list, then select a remote port. Leave the local port at zero for automatic allocation or specify a free port. Review the mapping before starting the forward. Use the active forwards tab to open the HTTP link or stop the listener. The forward stays available after the window closes. When the list is empty, **Available services** returns to setup without opening a port. If a request fails, the editor stays on the setup tab so you can correct the port and retry. Cancelling a request keeps previously active forwards open.

Use an HTTP service for the browser preview. The connection between Master and node uses the paired TLS channel. Local applications on the Master computer can reach the loopback listener, so keep authentication enabled on sensitive development servers. AgentGrid does not rewrite URLs, cookies or Host headers.

On the Master's computer, use the following command to inspect the local forwarding status file.

```sh
agentgrid-node service status
```

The output identifies the node, native workspace, remote port and local preview URL. Two nodes can use the same remote port while the Master assigns different local ports. An explicitly selected local port must be available before a forward can open. Revoking the grant or closing the workspace ends its forwards.

The service commands read the selected AgentGrid profile. Set `AGENTGRID_HOME` before running them when the node or Master uses a separate managed profile. These commands preserve the internal Windows service entry point.
