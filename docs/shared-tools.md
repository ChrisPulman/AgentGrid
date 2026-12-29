# Project skills and MCP servers

Choose a saved project in the Master. Open **Skills and MCP → Manage project tools…** and select the host that will run the provider. Each host keeps its own registrations per project and authenticated submitting peer. Repeat setup on the hosts that need the tools. A delegated run submitted by another peer only sees that peer's approved registrations.

## Enable access

On the node, run `agentgrid-node shared-tools allow` for its local Master. For a paired Master, append its paired name, for example `agentgrid-node shared-tools allow "Studio PC"`. Select **Refresh**. This grant permits the Master to manage project instructions and contact MCP servers from this node, including loopback services. Grant it only to trusted peers.

## Register a capability

1. Select **New entry**. Give it a name and version. Use up to 48 ASCII letters, digits, underscores or hyphens. The name `agentgrid_memory` is reserved.
2. For a skill, paste reviewed Markdown instructions and leave the endpoint and credential blank. The node appends the instructions to supported project runs. Skills can influence tool execution. Keep secrets out of instructions.
3. For an MCP server, leave Markdown blank and supply its exact HTTPS URL or an HTTP URL with a literal loopback address. Omit credentials, query strings and fragments. The server must already run and support stateless Streamable HTTP with JSON responses, protocol 2025-03-26, initialization and tools/list. Session IDs, SSE streams, redirects and stdio package installs are unsupported.
4. For bearer authentication, set a variable such as `AGENTGRID_MCP_DOCS` in the node process environment before startup. Set `AGENTGRID_MCP_DOCS_URL` to the exact endpoint as well. Enter only `AGENTGRID_MCP_DOCS` in the Master. Reserve this prefix for node secrets. The node resolves the token and filters these variables from provider processes. Providers receive a temporary local URL. This does not isolate other processes running as the same OS user.
5. Select **Test connection** to validate the skill or discover server tools without saving. Review the names, then choose **Install new**. Installation and updates repeat discovery. A duplicate name or failed probe leaves existing entries intact. Refresh after a concurrent edit.

## Provider support

| Provider | Project skills | Project MCP |
| --- | --- | --- |
| Claude Code and Codex CLI | Instructions | Per-run HTTP configuration |
| ACP providers | Instructions | Requires HTTP MCP support |
| Pi | Instructions | Unavailable |
| Hosted jobs | Unavailable | Unavailable |

Expand **Provider compatibility and effective tool names** to inspect the node's discovered settings. Resolve conflicts with native names before running. AgentGrid leaves provider files untouched. Shared servers expose only the tools approved at discovery. The project can hold up to 32 entries with a combined 256 KiB storage budget including rollback versions.

## Update or revoke

The test, install and update buttons stay below the editor as you scroll through the skill and provider details. Select an entry, edit it and choose **Update selected**. **Roll back** swaps the current and previous versions with a fresh revision. **Remove** deletes both versions. Updates, rollback and removal invalidate the previous MCP route. Start a new run to pick up changes. Instructions already delivered to a session remain in its history.

Use `agentgrid-node shared-tools revoke` with the same Master name, if applicable, to withdraw access across projects. This preserves registrations and denies further proxy calls. It cannot reverse completed operations. Rotate credentials separately on the host if necessary.
