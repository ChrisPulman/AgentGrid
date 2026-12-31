# Release channels and development previews

The update icon next to Settings opens **AgentGrid updates**. The expanded sidebar and the compact rail lead to the same window. You can also open it from **Settings → General → Updates**. Check, download, install and restart there. Hover over each icon for its action. The clock postpones the current offer until restart. Closing the window leaves the update available. There is no separate release notification. Leave **Include preview releases** off for stable releases. Turn it on to include previews, then choose **Check for updates**. Automatic checks use the same saved preference. Changing channel discards the previous offer and leaves the installed client, work and draft alone.

Stable follows GitHub's latest release and rejects prerelease version labels. Preview compares semantic versions across the most recent 100 public releases, including stable releases. Drafts are excluded. A rate limit, network error or invalid response can prevent discovery. A listing is only an offer.

**Update** checks the signed release for this platform. A mismatched version, incompatible signed protocol or invalid signature prevents the transfer. Existing file checks and startup trials still apply. Automatic distribution to other hosts is restricted to stable versions. Use the host update controls separately for each machine that should receive a preview.

## Recovery

While an installation or restart is pending, AgentGrid keeps the selected channel fixed. You can still change automatic checks. If **Update request failed** appears, read the node error in the same window, restore the local connection, and retry the install or restart action. Save your draft and finish active tasks before retrying. A failed request does not confirm whether the node received it.

Wait for active work to finish and save your draft before explicitly restarting. Automatic restart waits for an idle client without a draft. Updates use the existing installation journal and keep the previous programs through the startup trial. Failed startup or an unhealthy trial restores the previous programs. A preview that passes its trial becomes the installed version. Switching back to stable selects future offers and does not force a downgrade or undo migrations.

## Try a development frontend alongside the installed client

Use this for a local build from a developer you trust. It requires a ZIP and an independently verified SHA-256 digest. **The build runs with your account's permissions.** The temporary profile protects against accidental state sharing. It is not a sandbox. A digest copied from an untrusted download offers no assurance about the publisher.

1. Package the desktop publish output at the root of a ZIP, including the native launcher named `AgentGrid.exe` on Windows or `AgentGrid` on Linux and macOS. Use a build that supports isolated frontend startup. Include its required libraries and a UTF-8 file named `agentgrid-preview.txt` at the archive root.
2. Write the build's runtime identifier and grid protocol in the marker, separated by a slash. Examples for protocol 5 include `win-x64/5`, `linux-x64/5` and `osx-arm64/5`. The launcher requires an exact match. The marker is a compatibility declaration by the trusted developer.
3. Start the installed desktop executable with `AgentGrid --preview-frontend <zip-path> <trusted-sha256>`. Use the 64 hexadecimal characters of the trusted digest. Quote paths containing spaces.
4. Look for **Development preview** in the temporary window title. The installed Master stays open with its original drafts and live tasks. The preview starts without opening a local node, importing pairings, scheduling jobs or starting update watchers. Avoid pairing production nodes for UI experiments.
5. Close the preview window to return to the installed client. The launcher waits for the child, removes its temporary application and profile, and returns the child's exit code. A forced launcher shutdown can leave temporary files behind.

The launcher rejects an invalid pin, incompatible marker, unsafe archive paths, links and oversized archives. Limits are 512 MiB per ZIP or file, 1 GiB expanded and 4,096 entries. A launch failure leaves the installed client and node untouched.
