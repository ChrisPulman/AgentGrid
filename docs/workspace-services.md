# Workspace services

Workspace services let you reach a running TCP service on a connected node through a loopback port on the Master's computer. For example, preview a web app running on a Linux build machine from the Windows Master, or give a local tool access to a development API on another node. Start the app yourself and choose its service port. AgentGrid only forwards traffic after approval.

The node owner first approves an **exact workspace, port and Master**. The Master then discovers approved ports that are listening and opens a local forward when you request one. For an HTTP app, the resulting `http://127.0.0.1:<local-port>/` URL can be opened in the preview or a browser on the Master. The remote port and the local port can differ.

## Try it on one computer

This example uses the .NET SDK to create a small HTTP app. Substitute an existing project and its listening port if you already have one. Run the commands as the user running the node and Master. `agentgrid-node` below means the installed executable on your PATH; when running from the AgentGrid source tree, replace it with `dotnet run --project <absolute-path-to-AgentGrid>/src/AgentGrid.Node --`.

1. Create an example app in an ordinary, existing parent directory. For example, in PowerShell:

   ```powershell
   dotnet new web -o C:\work\service-demo
   dotnet run --project C:\work\service-demo -- --urls http://127.0.0.1:3000
   ```

   Leave that terminal running. Check `http://127.0.0.1:3000/` on this computer. Wait until the app says it is listening before continuing.
2. Open the same project folder in the Master and choose **Project → Services**. Select this computer and the workspace. Enter `3000` in **Service port** and choose **Allow port**. This saves the approval and refreshes the list. It does not open a forward.

   Alternatively, approve and check the service from a second terminal on this computer:

   ```powershell
   agentgrid-node service allow --directory "C:\work\service-demo" --port 3000
   agentgrid-node service list --directory "C:\work\service-demo"
   ```

   The list should include `tcp 127.0.0.1:3000`. Omit `--master` only for the Master running as the same local user.
3. **Available services** checks automatically when you select a workspace. If you started the server or granted access from a terminal after opening this window, choose **Refresh services**. Select port `3000`, leave **Local port** at `0`, and choose **Forward selected service**.
4. Under **Active forwards**, select the mapping and choose **Open preview**, or choose **Copy local URL** and paste the address into a browser. If your selected forward closes, select another row before opening, copying or stopping it. The automatically chosen local port need not be `3000`. The forward remains open when you close the Services window.

To finish, choose **Stop selected forward** and return to **Available services**. Enter `3000` and choose **Revoke port**. This also works for a stopped service. The equivalent terminal command is

```powershell
agentgrid-node service revoke --directory "C:\work\service-demo" --port 3000
```

Stop the example app in its terminal when finished.

## Forward from another computer

Install and connect a node on the other computer first. Pair it with the Master and map the project to an existing folder on that node. For WSL or SSH managed nodes, follow [Remote nodes](remote-nodes.md#pair-and-reconnect); for another computer see [Connecting computers](https://github.com/ChrisPulman/AgentGrid/wiki/Connecting-computers). The workspace path in the grant must be the **native path shown for that node** in Services, not the path on the Master's computer.

For example, on a Linux node as its owner, create and start a sample HTTP app (replace `/home/dev/service-demo` with your own absolute path):

```sh
dotnet new web -o /home/dev/service-demo
dotnet run --project /home/dev/service-demo -- --urls http://127.0.0.1:3000
```

Leave it running. In another terminal on that node, check the exact paired Master name and approve its access:

```sh
agentgrid-node masters
agentgrid-node service allow --directory "/home/dev/service-demo" --port 3000 --master "MY-MASTER"
agentgrid-node service list --directory "/home/dev/service-demo" --master "MY-MASTER"
```

Replace `MY-MASTER` with the uniquely named paired Master reported by `masters`. On the Master, open the mapped project, choose **Services**, select that node and native workspace, refresh, and forward port `3000` as in the local example. On the node, revoke it when finished:

```sh
agentgrid-node service revoke --directory "/home/dev/service-demo" --port 3000 --master "MY-MASTER"
```

The commands read the selected AgentGrid profile. For a managed WSL or SSH node, set `AGENTGRID_HOME` in the node owner's terminal to that profile's managed home before running `masters` or service commands. The profile identifier and executable location are described in [Remote nodes: permissions and removal](remote-nodes.md#permissions-and-removal). An ordinary node uses its normal profile unless configured otherwise.

## Troubleshooting

- **No node or workspace to select:** open the project, connect the node, and map an existing native folder to the project. Check the selected node and path in Services.
- **No approved services listed:** run `service list` on the node with the same absolute workspace and Master name. Ensure the app is still running and listening on the registered port, then refresh in Services. Approval alone does not start a listener. The inventory includes IPv4 loopback and IPv4 wildcard listeners; IPv6-only and other loopback addresses are excluded.
- **The service command fails:** check that the directory exists, is absolute, accessible and has no linked path components; check the port is 1–65535 and the named Master is paired and unique. Confirm `AGENTGRID_HOME` points to the node's profile. Re-pairing or changing the Master's credential invalidates its old grants; approve the port again.
- **Forward fails or disappears:** check the node connection and workspace mapping. A requested local port may already be in use; use `0` or choose a free port. An existing forward for the same service must be stopped before choosing a different local port. Revoking approval or removing the workspace closes its forwards.
- **Forward opens but the page fails:** test the app at `http://127.0.0.1:3000/` on the node, substituting its actual port. Traffic always targets the node's `127.0.0.1`, even if the app listens on a wildcard address. Check the app's Host validation, redirects, absolute URLs and cookies: AgentGrid does not rewrite them. The generated preview URL uses HTTP; use an HTTP service for browser preview.

On the Master's computer, inspect active forwards in its selected profile with:

```sh
agentgrid-node service status
```

It reports the node, native workspace, remote port and local URL. Use the Master's `AGENTGRID_HOME` if it has a separate profile.

## How approval works

The grant is specific to the current Master credential, exact existing workspace and port. A parent or child directory is a different workspace. Registration records the owner's choice; AgentGrid cannot infer a process's working directory from a listening socket. A replacement process using the same approved port inherits the route until it is revoked. Missing, linked or unreadable workspace paths and damaged consent files deny access.

The Master-to-node connection uses the paired TLS channel. The forwarded listener is bound to the Master's IPv4 loopback interface, where other local applications can reach it. Keep authentication enabled for sensitive services and revoke access when no longer needed. Closing the Master ends its forwards.
