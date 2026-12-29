# Application plugins

Open **Settings → General → Manage plugins** in the Master. Choose a local JSON file or directory, a pinned Git revision, or a team catalog. Select **Review plugin** and verify the publisher, source, version, digest and contributions. The permission review replaces the source form. Scroll through the revision details. **Back** discards the pending approval and keeps the source fields for editing. Activate only if you trust the content. Activation uses the reviewed copy even if the source changes.

## Author a plugin

Save this example as `agentgrid-plugin.json` in a folder of your choice. Use UTF-8 without a byte order mark.

```json
{
  "apiVersion": 1,
  "author": "studio",
  "id": "studio.notes",
  "version": "1.0.0",
  "name": "Release notes",
  "panel": "Check the target branch and changelog before publishing.",
  "accent": "#4077BA",
  "extension": ".notes",
  "language": "Release notes",
  "snippet": "\n## Verification\n"
}
```

The API accepts a single JSON object up to 32,768 UTF-16 code units. Names are case sensitive. Use a lowercase author slug, a dotted identifier starting with that slug, a three-part numeric version and a short display name. Include at least one contribution. Unknown fields, duplicate properties, malformed text and unsupported API versions fail review.

| Permission | Fields | What the Master allows |
|---|---|---|
| panel | `panel` | Show a labeled, plain text card on the Grid tab, up to 2,048 characters |
| theme | `accent` | Replace the accent with a six-digit RGB hex color. AgentGrid chooses the label contrast. |
| language | `extension`, `language` | Identify matching files with a language label in the workspace editor |
| editor | `extension`, `snippet` | Append literal text, up to 8,192 characters, to a writable document on explicit request. Review and save the buffer separately. |

Use a single lowercase file suffix starting with a dot for language and editor contributions. Matching ignores case. In ascending identifier order, the first matching editor plugin and the last accent take precedence. The API does not execute plugin code, load markup, run language servers, read project files or start MCP servers.

## Pin a repository or share a catalog

For Git, commit the manifest as a regular file at the repository root. Supply the HTTPS repository URL and full 40-digit commit ID. The Master uses a local Git installation and a temporary bare repository. It reads the manifest directly from the commit. The repository must allow fetching that revision. Redirects, embedded credentials, prompts, global Git configuration and credential helpers are disabled. A Git manifest is limited to 64 KiB.

For a private catalog, distribute a JSON file through a location with team access controls. Each entry pins both the revision and the SHA-256 digest of the exact manifest bytes, including line endings. Replace all example values below with your verified release data.

```json
[
  {
    "id": "studio.notes",
    "author": "studio",
    "url": "https://git.example.com/studio/notes.git",
    "commit": "0123456789abcdef0123456789abcdef01234567",
    "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"
  }
]
```

Choose **Private JSON catalog**, select the file and click **Load catalog**. Choose an entry and review it. Loading the index alone makes no Git requests. A catalog accepts at most 256 distinct entries and 256 KiB. The Master verifies the publisher, identifier and digest against the selected entry. The catalog file is the trust anchor. Keep write access restricted to reviewers. Direct local and Git sources declare their publisher without a verified signature. For a repository requiring interactive credentials, use a trusted local copy.

## Update and recover

Review the same identifier from the same source with a different version. Changes take effect upon activation. Select the installed identifier and **Review rollback** to inspect the previous version before restoring it. **Revoke access** removes the current and previous copies and withdraws contributions immediately. Existing user edits remain in the buffer.

Approvals live in the Master profile under `plugins`. Restarting uses those snapshots without fetching source data. Failed reviews leave active versions intact. The Master skips damaged or incompatible records independently and reports the count in the manager. Keep the profile private. Digests detect accidental changes and do not protect against someone who can rewrite the profile.
