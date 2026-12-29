# Project secrets

Use a named reference when a local provider needs a credential. AgentGrid stores the reference on the executing node. The Master requests a public alias and shows an approval for each run. Only approve providers and projects you trust with the value.

## Register a reference

In a saved project, open **Skills and MCP → Request a project secret…**. Enter a public suffix such as `DOCS`. In a small window, scroll the setup instructions above the fixed Cancel and Insert reference buttons. Expand **Node owner setup** to see a command with the project identifier. Run the command on each intended execution host, using the same node profile as AgentGrid.

Choose one of these examples and replace the project ID and reference. Keep the value out of command lines and chat.

```text
agentgrid-node secrets allow <project-guid> AGENTGRID_SECRET_DOCS keychain project-docs 15
agentgrid-node secrets allow <project-guid> AGENTGRID_SECRET_DOCS aws team/docs 15
agentgrid-node secrets allow <project-guid> AGENTGRID_SECRET_DOCS op op://Engineering/Docs/token 15
```

The number is the grant lifetime in minutes, from 1 to 1440. Append the paired Master name in quotes for a remote connection. Omitting it grants the local Master access. The grant belongs to that authenticated peer and project on that host. When another peer submits a delegated run it needs its own authorization.

| Source | Required on the node |
| --- | --- |
| Windows keychain | A generic credential in the node user's Windows Credential Manager. Use its exact target name. The password must contain UTF-16 text. |
| macOS keychain | A generic password accessible to the node account through the system security command. Use the service name. |
| Linux keychain | A working Secret Service session and secret-tool. The reference is the value of the service attribute. |
| AWS Secrets Manager | AWS CLI v2 and a configured region and identity with access to the named secret or full ARN. Reads the complete SecretString. Binary values are unsupported. |
| 1Password | 1Password CLI with OP_SERVICE_ACCOUNT_TOKEN in the node environment. Use op://vault/item/field or op://vault/item/section/field. |

Use system installations. On Windows the executables are resolved under Program Files in Amazon/AWSCLIV2 or 1Password CLI. On Unix the node checks /usr/bin, /usr/local/bin, /opt/homebrew/bin and /opt/aws-cli/v2/current/bin. Credential CLI calls have a 30 second deadline. Use single-line values up to 8192 characters. The node does not install or sign in to vaults.

## Request and review

Select **Insert reference**. The draft contains a marker such as `{{secret:AGENTGRID_SECRET_DOCS}}`. Mention the intended operation and tell the provider to use the environment variable without printing it. At most eight distinct names are supported in a turn. Hosted providers and read-only runs cannot receive these grants.

Verify the provider, machine and requested names in the approval. **Deny** stops the request before lookup. **Allow** lets the node resolve the names, check the grants again and launch the provider. Missing references, changed approvals and expired grants fail closed. An alias in a repeated prompt can produce a new approval.

The draft warning detects common provider tokens, private keys, bearer headers and credential assignments. **Redact suspected secrets** replaces detected text and removes affected reference excerpts. Review the result. Rotate any real credential that was already exposed. Pattern detection cannot recognize all passwords or scan arbitrary attachments.

## Revoke and audit

```text
agentgrid-node secrets list <project-guid>
agentgrid-node secrets revoke <project-guid> AGENTGRID_SECRET_DOCS
```

Use the same optional paired Master name as for registration. List shows aliases, providers and deadlines. The node checks active grants every second and stops the run on expiry, removal or loss of pairing. Revocation cannot undo work already performed. Rotate the value in the vault if required.

The node's private secret-audit folder records time, project, task, run, peer hash, decision and public aliases. The registry in secret-consents holds references. Keep aliases and vault item names free of sensitive content.

## Boundaries

Values stay out of AgentGrid's task request, stored provider settings and command arguments. AgentGrid filters literal values in provider output before recording events and rejects matching memory requests. It also filters provider error output. A provider and its children receive the environment and can use it, write files or send data to remote services. AgentGrid cannot reliably detect transformed or fragmented values, clean files written by an agent or control a provider's own session logs. Keep credentials out of files, diffs, screenshots and command output. Use narrowly scoped, short-lived credentials and an isolated OS account where appropriate.
