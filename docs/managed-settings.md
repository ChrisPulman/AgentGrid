# Managed settings

Each node reads its own policy before admitting a provider run. Use **Project → Effective settings** in the Master and select an online host to see which values apply. Machine scope excludes the project and local layers. Refresh after editing a file. A failed refresh clears the previous report and shows the host and error in place of the empty table. Check connectivity and choose **Refresh** to reload the report.

For the same inspection on the node, run `agentgrid-node settings effective`. To include a project, append its GUID and the absolute path to its checkout on that node. For example,

```sh
agentgrid-node settings effective 00112233-4455-6677-8899-aabbccddeeff /work/example
```

## Order and ownership

The following paths are relative to the node profile, except for the project file. Each file is optional. Provision the machine and remote configuration on each node and protect those paths with operating system permissions.

| Order | Source | Location |
|---|---|---|
| 1 | Default | Provider effort and existing AgentGrid permissions |
| 2 | Machine | `managed/machine.json` |
| 3 | Remote | `managed/remote.url` containing one HTTPS URL |
| 4 | User | `managed/user.json` |
| 5 | Project | Nearest `.agentgrid/settings.json` within the checkout, or in the working folder outside Git |
| 6 | Local | `managed/local/00112233445566778899aabbccddeeff.json` using the project GUID without hyphens |

Later layers replace unlocked preferences. They may lower the permission ceiling or disable a capability. They cannot restore a disabled capability or raise the ceiling. Machine and Remote may lock values they explicitly set. A locked value ignores subsequent changes. The stricter of the node owner and Master limits always applies, including when a managed permission is locked. Existing approvals, project grants and export consent still apply.

For example, a machine owner can disable hosted work and cap permission while leaving effort adjustable.

```json
{
  "allowCloud": false,
  "locked": ["allowCloud"],
  "maxPermission": "Supervised",
  "defaultEffort": "medium"
}
```

| Key | Accepted values and effect |
|---|---|
| `maxPermission` | `ReadOnly`, `Supervised`, `AutoEdit`, `Full` in increasing order. Excess requests are refused. |
| `defaultEffort` | `low`, `medium`, `high`, `xhigh`. Explicit run effort wins unless locked. Provider support varies. |
| `allowCloud` | Set to false to refuse hosted jobs. |
| `allowSharedTools` | Set to false to omit shared project tools and instructions. |
| `allowSecrets` | Set to false to refuse project secret requests. |
| `allowSharedMemory` | Set to false to prevent shared task memory setup and refuse runs requesting it. |
| `allowCloudMemory` | Set to false to refuse hosted runs requesting shared memory export. |

## Validation and recovery

Use a UTF-8 JSON object of at most 64 KiB. Names are case sensitive. Use JSON booleans for the capability flags. Unknown fields, duplicate keys, invalid values and unsupported locks invalidate the report. A remote document must include a future UTC `expiresUtc` ending in `Z`, for example `"2030-01-01T00:00:00Z"`. Local files may also specify an expiry.

The node fetches the configured remote document on each evaluation with a ten-second deadline. Use a direct HTTPS endpoint without credentials, query parameters or redirects. No previous response is reused. If a configured endpoint is unavailable, a document is malformed or an expiry has passed, the node refuses admission. Repair the source and refresh before retrying. An in-progress run keeps its admission decision. Different hosts and worktrees can have different settings.
