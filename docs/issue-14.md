# Reusable skill and MCP bundles

The node owner can review and enable the same bundle for several local project folders. Each project has its own approval and revision history. Bundle origin, version, requested permission, compatible agent and every supplied file are shown before approval.

This initial provider supports local Claude Code through its documented [`--plugin-dir` mechanism](https://code.claude.com/docs/en/plugins/create). It loads the approved plugin for a run without changing Claude settings, marketplace registrations, project files or existing MCP configuration. Other providers and cloud agents refuse dispatch when the project has an enabled bundle. Use a Claude Code release whose `claude --help` lists `--plugin-dir`. Provider or organization policy can still prevent a plugin from loading.

## Create and review a bundle

Save a UTF-8 JSON document such as `review-bundle.json`.

```json
{
  "Id": "review",
  "Origin": "https://example.org/team/review",
  "Version": "1.0.0",
  "Permission": "Supervised",
  "Files": {
    ".claude-plugin/plugin.json": "{\"name\":\"review\",\"version\":\"1.0.0\"}",
    "skills/review/SKILL.md": "---\nname: review\ndescription: Review a proposed code change\n---\nExplain the change and identify correctness risks."
  }
}
```

Only `.claude-plugin/plugin.json`, `skills/<name>/SKILL.md` and `.mcp.json` are supported. Plugin metadata is limited to `name`, `version` and `description`. Names use ASCII letters, digits and hyphens. Skill scripts, additional assets, custom agents and plugin hook files are unsupported. The manifest name and version must match the bundle. See the provider's [plugin layout reference](https://code.claude.com/docs/en/plugins/manifest-reference).

An optional `.mcp.json` entry uses the provider's `mcpServers` object. This release supports local stdio servers with absolute executable paths only. Review command arguments and environment settings as executable configuration. Do not put credentials in a bundle. Remote transports and unresolved command names are refused before agent dispatch. Executable presence is checked without launching the server. Authentication, connection health and tool availability are reported by the provider after startup.

Run the following command on the node, under the same account and `AGENTGRID_HOME` used by the node.

```text
agentgrid-node bundle review review-bundle.json
```

Read the actual skill instructions and MCP configuration. Verify the origin independently. Origin and permissions are author declarations, not publisher signatures or a sandbox. The run must meet the declared minimum permission, and the ordinary node and provider permission controls still apply. A skill can contain executable instructions, so approve only content you trust.

Copy the full uppercase approval digest printed by review. Approval binds the exact document bytes, including whitespace. Changing the file requires a new review and approval.

## Install and reuse

```text
agentgrid-node bundle install "C:\Projects\Example" review-bundle.json APPROVAL_DIGEST
agentgrid-node bundle list "C:\Projects\Example"
```

For another project, repeat install with that project's exact local working folder. The JSON document is reusable. Approval stays local to this node and exact project path. It does not travel in Git, through a master request or to another node.

Dispatch verifies the approved files before starting an agent. Extra, missing or changed files, links in bundle storage, incompatible agents and insufficient run permission block dispatch. Snapshots are passed as local plugin folders to Claude Code. They are not copied into disposable project workspaces. Bundle state never comes from a project checkout.

Install and state changes affect future starts. Stop and restart an active conversation when changing its bundles. Existing provider configuration continues to load through the provider's own normal rules.

## Update, disable and rollback

Review the new document before updating. Each update retains the prior approved revision.

```text
agentgrid-node bundle review review-bundle-v2.json
agentgrid-node bundle update "C:\Projects\Example" review-bundle-v2.json NEW_APPROVAL_DIGEST
agentgrid-node bundle list "C:\Projects\Example"
agentgrid-node bundle rollback "C:\Projects\Example" review PREVIOUS_APPROVAL_DIGEST
agentgrid-node bundle disable "C:\Projects\Example" review CURRENT_APPROVAL_DIGEST
```

List prints the current digest, previous digest and enabled state. Rollback verifies both retained snapshots and swaps them, so a second rollback returns to the other revision. Disable removes the plugin arguments from future runs and remains available after plugin files change. Update a disabled bundle with a newly reviewed revision to enable it again.

## Recovery and platform differences

State is under the node's `bundles` folder in AgentGrid home, indexed by the normalized absolute project path. The default home is the operating system's local application data folder under `AgentGrid`. `AGENTGRID_HOME` overrides it. Keep this owner storage protected with the same account permissions as node settings. Back it up before manual recovery.

Embedded hosts use their own `NodeStore` folder for approvals. The standalone CLI uses the `node` folder under its selected `AGENTGRID_HOME`. An embedded host with a different folder has separate approvals and must expose management using its own store. Default CLI changes do not apply to that custom host. Tests inject temporary bundle stores and do not read or write live owner approvals.

If dispatch detects modified files, disable the bundle first. Do not overwrite a modified snapshot to make an integrity error disappear. Stop node work, back up the affected bundle folder, move that folder out of owner storage, then install an independently reviewed source document again. An interrupted first install may leave a bundle folder without `state.json`. Back up and move that incomplete folder out before retrying. Unreferenced snapshots left after a failed pointer update are inert.

No provider configuration is replaced during install or recovery. A failed install does not publish the new approval pointer. Rollback refuses tampered snapshots rather than silently restoring different content.

Windows, Linux and macOS use the same CLI and plugin layout. Quote paths containing spaces. Windows project bindings ignore path case. Linux and macOS bindings preserve it. MCP executable paths and executable permissions are platform specific, so review and approve an adapted bundle on each platform. Claude Code must be installed and signed in for the node's execution account. Service and interactive accounts can have different AgentGrid homes and provider credentials.

The feature adds no GUI. Terminal keyboard input and normal terminal themes apply. Automated tests exercise lifecycle, exact approvals, project separation, preservation, unsupported providers, missing servers, unsafe paths and tamper recovery using temporary owner storage. Provider startup and operating system integration require a configured local Claude Code installation and are not simulated as a successful live install.
