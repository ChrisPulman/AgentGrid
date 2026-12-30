# Workspace browser

On the desktop Master, choose **Browser → Open workspace browser**. Use an installed Chrome, Edge or Chromium executable. Check **Settings** if automatic discovery fails. The browser starts on demand with a dedicated data directory and a local debugging connection. It displays snapshots in the Master and forwards mouse, wheel and keyboard input. Closing the last tab stops the session.

## Navigation

Enter a loopback address such as `http://127.0.0.1:8080/` or an HTTPS URL. For an external site, check the displayed scheme, host and port before approving. Editing the address cancels that review. **Go** reuses a matching tab. **+ Tab** opens a separate one. A redirect to another origin can fail, including a sign-in redirect. Open the destination explicitly to review it. Downloads are disabled.

The origin rule limits document navigation. Pages can still fetch external scripts, images and other resources. Only open sites you trust. The existing annotation preview retains its own loopback restrictions.

Under **Settings**, optionally route clicked web links from conversation text through this window. This choice lasts for the window lifetime and leaves operating system defaults unchanged. Guest review and remote browser sharing have separate controls.

## Inspect a page

For a worker on a paired node, [grant one tab to an agent](browser-control.md). Each page action needs a separate decision in the Master.

Open **Settings** beside **Developer tools**. The preferences panel appears to the right of the page and scrolls independently. Choose a desktop, tablet or mobile viewport to adjust CSS dimensions for the profile. These presets do not emulate device hardware. **Developer tools** shows limited, read-only console and network history. Avoid sharing logs that may contain private page content. The window does not offer a JavaScript prompt, a debugger or a complete Chromium UI.

## Profile data and consent

Tabs in a profile share cookies and site storage. Stop the browser to switch profiles. Clearing cookies affects the active profile only. Open pages may create new cookies immediately. Delete a stopped profile to remove its other local site data. Protect the Master data folder as you would browser session files.

* **Imports** accept reviewed bookmark and viewport JSON only. See [format and consent](browser-profiles.md). There is no migration of personal browser directories or authenticated sessions.
* **Extensions** are disabled. No extension installation or permission grants are offered.
* **Passkeys** cannot be imported or exported. Platform authenticator dialogs are unsupported in the embedded view.
* **Credentials** stay outside the import format. New profiles disable browser password saving and sync is disabled. Signing in can still leave persistent authentication cookies or site data.

The live TUnit checks use a loopback fixture and temporary profiles. Set `AGENTGRID_PREVIEW_BROWSER` to a supported executable to include them. Keep the normal Chromium sandbox enabled.
