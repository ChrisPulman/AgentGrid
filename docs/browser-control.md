# Let an agent test one browser tab

The desktop Master owns the browser. The worker runs commands on a paired AgentGrid node. Both computers need versions that support browser control. Start with a dedicated profile and a test site you trust.

The node reserves a local endpoint and finishes sending the readiness message before processing browser requests. If setup fails, create a fresh grant and use its new key.

1. In **Browser → Open workspace browser**, open the page and select its tab.
2. Expand **Agent control**, choose an online node, enter a short agent label and select **Grant for 10 min**. Reopen the window to refresh the node list after pairing.
3. Choose **Copy key**. Set the **value** of `AGENTGRID_BROWSER` in the intended agent process on that node using a private environment setting. Avoid chat, command arguments, shell history and persistent configuration. Clear the clipboard after transfer.
4. Check the controller, tab and origin shown in the Master. For each request, inspect the exact arguments and current page before choosing **Allow once** or **Deny**. Revoking ends access even during review.

The displayed name labels a capability. Anyone running as the node user with a copy of the key can request actions under that name. The node accepts requests on a same-user pipe and relays them over its pinned TLS connection. No remote debugging port or general script execution is offered through the CLI.

## Commands

Run `agentgrid-node browser` followed by one of these commands on the selected node.

| Command | Result |
| --- | --- |
| `status` | Grant scope and viewport dimensions. Does not read page content or prompt for an extra decision. |
| `inspect` | Up to 100 public controls with viewport coordinates, omitting text and field values. |
| `navigate URL` | Absolute address on the same scheme, host and port. |
| `click X Y` | Click a public standard control at integer CSS pixel coordinates. |
| `type` | Insert plain text read from standard input into a focused public text field. The approval shows the text. Never supply a password or secret. |
| `screenshot` | A base64 JPEG of the viewport on standard output. Check the visible page for sensitive material before approving. |

## Limits

Switching tabs, closing the browser, expiration, disconnection or revocation ends the grant. Stopping the Master closes an idle relay too. Pending callers lose their connection and must obtain a fresh grant. A request times out after 90 seconds. Cancelling a pending request can end the entire connection. Revocation cannot undo an action the website already received.

File URLs, cross-origin document redirects and downloads are blocked. The browser rejects detected private and file controls. A screenshot can still show sensitive text that the site has not marked private. A click can submit a form or modify remote data. Review each request in context. The document origin restriction does not sandbox scripts or prevent the page from fetching third-party resources.
