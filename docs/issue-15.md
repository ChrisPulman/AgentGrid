# Project tool, path and network policies

The node owner imports required policies with `agentgrid-node policy set <json-file>`. Masters cannot edit these policies through the grid. The store is `node/project-policies.json` inside AgentGrid's state folder. Protect this folder with the operating system account permissions. Never share the node account with an untrusted agent. An agent with permission to change owner settings can defeat any application policy.

Use the stable project identifier from the project configuration and its absolute original folder. For example

```json
{
  "ProjectId": "b5037f3c-22ae-4491-8421-44d667d96ca4",
  "Folder": "C:\\Projects\\Example",
  "Default": "allow",
  "Rules": [
    { "Kind": "tool", "Target": "shell", "Decision": "ask" },
    { "Kind": "path", "Target": "C:\\Private\\secret.txt", "Decision": "deny" },
    { "Kind": "network", "Target": "example.com", "Decision": "deny" }
  ]
}
```

Rules use `tool`, `path` or `network`, with `allow`, `ask` or `deny`. Targets are exact literal names. A lone `*` matches all resources of the selected kind. Paths must be absolute. Path and network comparisons ignore case. Tool names are case sensitive. Path rules do not mean directory trees and network rules do not mean URL prefixes. Use `*` when the restriction must cover every resource. Unknown fields are rejected to catch misspelled restrictions.

Preview a resource before starting work

```text
agentgrid-node policy preview b5037f3c-22ae-4491-8421-44d667d96ca4 tool shell
```

All matching deny rules take precedence over ask rules, which take precedence over allow rules. The default applies only when no rule matches. An allow rule never changes the existing access level or host consent requirements.

The preview also reports agent and OS enforcement support. Local Claude Code supports exact deny rules for `Bash`, `Read`, `Edit`, `Write`, `WebFetch` and `WebSearch` through its process-only `--disallowedTools` flag. For example, default `allow` and a `tool` rule denying `Bash` disables that tool even with Full access. This is a provider tool restriction, not an OS sandbox and does not prevent another allowed tool from performing similar work. Plugin directories configured with `--plugin-dir`, plugin code and hooks receive no added OS isolation. A plugin can perform equivalent actions through a different tool or hook. Use required path or network restrictions when that is the intended boundary and expect those runs to be blocked until their controls are supported. Other providers, wildcard tool denial and ask rules remain unsupported. See [Claude Code permissions](https://code.claude.com/docs/en/permissions). AgentGrid has no verified integration for filesystem isolation or network egress filtering. Windows, Linux and macOS therefore report these controls as unsupported. Native sandboxes or firewalls installed separately are not taken as proof that a particular run is protected. All rules are required. Any unsupported ask or deny rule, or a restrictive default, blocks the whole run before prompt preparation, workspace creation and driver invocation. Ask does not silently become allow and no fabricated approval dialog is shown.

Stop active runs and orchestrated tasks before changing policies. Policies govern new execution and transfer attempts and do not retroactively revoke already running processes or previously sent checkpoints. Project restrictions are checked on the owning host before a snapshot can be transferred to another host, including cloud destinations. Required policies also block admission to orchestration and checkpoint transfer because the system cannot attest future delegation and failover enforcement. Use a direct local Claude run for supported exact tool denials. They are checked again on the execution host using the stable project identifier, including resumed and failover runs. A request without a project identifier is conservatively blocked when this node has any restrictive project policy. A relocated workspace cannot bypass an identifier match. Owner folder matching normalizes trailing separators and rejects dot segments before normalization can hide a linked component and includes nested directories and parent directories that contain the protected project. Comparisons conservatively ignore case on all systems. A different project identifier cannot bypass an overlapping folder. Missing, inaccessible, relative and linked paths are ambiguous and block restricted execution. Symlinks and Windows junctions are rejected rather than trusted to preserve a boundary. Choose physical directories on Linux and macOS as well, including physical paths behind standard macOS aliases such as `/var`. This is admission checking and does not replace OS isolation against links created during a running process. Policies are local owner state and are never imported from project files or a master request.

A project with unsupported restrictions remains unavailable until a verified enforcement integration supports them. A local Claude exact tool deny policy is usable now. Transfer of any restricted project remains blocked because remote enforcement is not attested. To recover from an incorrect policy, have the owner review it and import a corrected document with the same identifier. Import replaces that project's entry atomically and preserves other projects. An explicit unrestricted policy uses default `allow` with an empty rules array. This is an owner decision to remove the restrictions. Never remove them merely to retry a failed run. Invalid policy files fail closed and require owner repair before work resumes.

This feature uses a terminal command and adds no graphical controls. No desktop session, live node installation or platform firewall is changed by the tests.
