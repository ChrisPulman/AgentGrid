# Preview a local web page

Open a project and choose **Preview local web page** in its project panel. Start the project development server yourself, then enter its exact local URL and the full path of an installed Chromium browser. Chrome, Edge and Chromium support this workflow through their DevTools protocol.

Only HTTP and HTTPS URLs using localhost or a literal loopback address are accepted. Credentials and fragments are rejected. The app connects from this computer, so a server on another grid node needs an explicitly configured local forwarding port. AgentGrid does not start a server or configure a tunnel.

HTTPS previews need a certificate trusted by the browser and operating system. Complete local certificate setup before opening the preview.

![Preview in the light theme](images/issue-10-light.png)

## Choose and review

1. Approve opening the local page and reading structural selection bounds, then choose **Open isolated preview**.
2. Choose **Select element**, then click a noneditable element in the browser. You can also focus an element with Tab and select it with Enter. Choose **Select region** to drag a rectangle instead. Escape cancels a picker.
3. Return to AgentGrid, describe the requested change and choose **Review selection**.
4. Review the exact annotation, approve adding it and choose **Add annotation to task draft**.
5. Review the task destination and the complete draft before sending the task normally.

The annotation contains the local origin, a structural element path or region, viewport bounds and your requested change. Paths use element names and sibling positions instead of IDs or classes. URL paths, queries, fragments, page text, input values and images are never included. Bounds are relative to the browser viewport at selection time. Keep layout and scroll position stable while reviewing.

Selecting an input, textarea, select, editable element or iframe is rejected. A region carries only coordinates, even if it crosses a sensitive field. There is no screenshot capture. Do not include secrets in your own description. Review is local until you explicitly add the annotation to the unsent task draft and send that task.

Changing the description clears the review and sharing approval. Navigation, reload or selecting another element invalidates the previous selection. Close the preview and reopen the exact URL after navigation. A picker cancels the target click so selecting a link does not follow it.

![Preview in the dark theme](images/issue-10-dark.png)

## Isolation and platform setup

Every preview uses a new temporary Chromium profile with no imported cookies, signed-in accounts or extensions. Closing the preview closes its owned browser process and removes that profile. Existing browser windows and profiles are not used. The debug endpoint binds to loopback with a random port and exists only while the preview is open. Other local processes can access a loopback debug endpoint, so use this on a trusted development computer.

On Windows, a typical Edge executable is `C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe`. Chrome may be under Program Files or the user application folder. On Linux, choose the actual executable installed by your package manager, such as `/usr/bin/chromium`. Sandboxed packages may restrict profile folders or debugging and need a browser installation that permits these features. On macOS, choose the executable inside the application bundle, such as `/Applications/Google Chrome.app/Contents/MacOS/Google Chrome`.

The controls inherit the application light or dark theme and use standard accessible input and button names. Tab moves through the controls, Space toggles consent and Enter activates a focused button. Dragging a region requires a pointer. Keyboard users can select a focused page element with the element picker.

## Recovery

If the server is unavailable, start it, check the exact port and reopen the preview. Redirects to a different URL require reopening that exact local URL. If the browser does not start, check its full executable path and permission to create temporary files. Browsers must support Chromium remote debugging with a separate profile. A failed connection times out and reports a recovery hint without sharing anything.

If a page changes, reloads or navigates during review, select and review again. After a redirect, close and reopen the exact local URL. Do not reuse an old annotation for a page whose layout changed.

If the browser was closed separately, close the AgentGrid preview and open a new one. If a crash or delayed browser lock leaves a profile behind, close that preview browser and remove its folder under the system temporary directory in `AgentGrid-preview`. These are disposable profiles. The app never deletes an existing personal browser profile.

## Verification

Focused TUnit tests cover URL restrictions, consent, redacted review text, invalid geometry, unopened browser failures, accessible names and keyboard focus in both themes. The same Avalonia headless tests can run on Windows, Linux and macOS. Screenshots on this page are generated by those headless tests.

Set `AGENTGRID_PREVIEW_BROWSER` to the full path of a Chromium executable to opt in to the real browser integration test. It launches a new headless process and a temporary loopback fixture server, checks element and region selection, blocks sensitive controls and rejects navigation and stale selections. It never attaches to an existing browser or a live user desktop. Without that setting, this optional integration test reports a skip. Native screen reader and window manager behavior still needs verification on each supported desktop platform.
