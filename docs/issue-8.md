# Control a task from a browser or phone

AgentGrid can share one active task with a trusted browser for 30 minutes. Browser access starts off. The desktop remains responsible for consent, permission scope and revocation. Closing AgentGrid ends the session. Closing its window while it stays in the background does not end the session.

Select the active task and open the **Browser** tab beside Grid and Project. Review the task and project contents before sharing them. The browser can read the conversation, task state, pending requests and the current project diff. A project diff can contain changes made by other tasks in that same project.

![Browser consent controls in the light theme](images/issue-8-consent-light.png)

![Browser consent controls in the dark theme](images/issue-8-consent-dark.png)

## Set up access

For a browser on the same computer, keep the default origin `http://127.0.0.1:8788`. Select the consent checkbox. Leave the three optional action checkboxes off for read-only access, or explicitly grant steering messages, stopping, and answers or permission decisions. Select **Enable for selected task**.

Open the displayed origin in the trusted browser. Transfer the access secret privately from the desktop and enter it in **Desktop access secret**. Select **Connect**. The secret remains in browser memory and is sent in a request header. AgentGrid does not put it in a URL, cookie, browser storage or saved settings.

For a phone, first provision your own private HTTPS tunnel or reverse proxy on the desktop. It must forward only to `http://127.0.0.1:8788`, preserve the HTTP method, body and Origin header, forward the Authorization header, and rewrite the upstream Host header to `127.0.0.1:8788`. Restrict tunnel access to your own authenticated devices or private network. Disable proxy caching and credential logging. Configure its exact HTTPS origin in AgentGrid before enabling access, for example `https://agentgrid.private.example`. Include a non-default port if needed. Do not include a path, trailing slash, query or fragment.

AgentGrid does not install a tunnel, open a firewall rule, change node bindings, or expose a listener on a LAN or public address. Do not forward the node port or use a public anonymous tunnel. HTTPS termination and private-device authentication are responsibilities of the tunnel operator. The application enforces its own independent task credential and exact Origin checks.

## Use the companion

Select **Refresh task** to read a new snapshot. On a small screen, the conversation and diff wrap, and forms remain in one column. Browser colors follow the device's light or dark preference. Labels, visible keyboard focus, normal Tab navigation and a status announcement support keyboard and screen-reader use.

If granted, write a steering message, select **Stop shared task**, answer the pending questions, or refuse a request. Each action asks for browser confirmation. Permission decisions use the existing desktop approval path and do not change the agent's permission level. The browser cannot create tasks, change projects, run arbitrary node commands, or administer nodes.

Each refreshed snapshot replaces its previous action ticket. Tickets last 60 seconds and are consumed on the first attempt. A changed task, leader, pending approval or desktop answer also makes an old action invalid. Refresh and review again after submitting an action. Actions are never retried automatically after a network error.

## Revoke and recover

Select **Revoke browser access** on the desktop to invalidate the secret and outstanding tickets immediately and close the loopback listener. Changes to action checkboxes require revocation and a new grant. Selecting another desktop task does not change the shared task. A new run in the same conversation requires a new grant.

**Forget secret** clears that browser's in-memory secret. It does not revoke another browser using the same grant. Revoke on the desktop if a secret was copied or disclosed. Create a fresh session after expiry, restarting AgentGrid, or a listener failure.

After reconnecting, refresh and review the current state. A message saying delivery is uncertain means the connection failed while sending. Check the desktop or refreshed task before deciding whether another action is needed. A rejected action does not grant permission. Offline hosts must reconnect before commands can be sent. Diffs can be unavailable while the project host is offline.

If access cannot start, check whether port 8788 is already used. If a private tunnel fails, first revoke access and test the local origin with a new local-only grant. An Origin mismatch requires correcting the configured exact origin or the proxy forwarding rules. Never disable those checks to repair a connection.

## Platform details and verification

Windows uses HTTP.sys through HttpListener. An ordinary account can need a URL reservation for the exact loopback prefix. If startup reports access denied, ask the computer administrator to reserve only `http://127.0.0.1:8788/` for your account. Do not reserve wildcard prefixes or run AgentGrid elevated as a workaround. Remove a reservation when no longer needed.

An administrator can substitute the actual account name in this reservation command. It grants permission to the exact loopback URL and does not start a listener.

```powershell
netsh http add urlacl url=http://127.0.0.1:8788/ user="DOMAIN\User"
```

After revoking access and stopping AgentGrid, the administrator can remove that reservation.

```powershell
netsh http delete urlacl url=http://127.0.0.1:8788/
```

Linux and macOS use the runtime's loopback HttpListener implementation. Port 8788 does not require privileged-port permission. The private HTTPS tunnel is independently configured for each platform. Browser access is available only while the desktop application runs, with the same consent and expiry rules on every platform.

Focused TUnit tests cover grant expiry, revocation, stale and duplicate tickets, exact origin validation, ambiguous form rejection, HTTP authorization, read-only scope, real node steering and stopping, and approval answers. Headless Avalonia tests check consent defaults, accessible names, Tab navigation and both themes and generate the images above. These automated checks use isolated fake nodes and loopback only. Native browser and screen-reader checks on Windows, Linux and macOS should verify the device's browser, HTTPS tunnel, keyboard order and light and dark preferences before relying on remote use. No public tunnel or live user installation was used during development.
