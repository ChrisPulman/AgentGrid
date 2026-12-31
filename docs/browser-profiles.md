# Dedicated browser profiles

Select a profile and open **Bookmarks** to add or remove a link. Changes save immediately. **Delete profile** has its own tab and requires confirmation for the named profile. This removes local browser data and does not revoke sessions on websites.

**Import settings** replaces the selected profile’s bookmarks and window dimensions. For example, importing `{"width":900}` removes every bookmark and sets the window to 900 × 800. Review both bookmark lists and the size change before confirming. Cookies and sign-ins stay unchanged. Changing tabs, profiles or input clears confirmation. If the saved profile changed before you applied the import, review it again.

AgentGrid stores each browser identity beneath the master's dedicated profile root in a directory named with its generated GUID. The `.agentgrid-profile` ownership marker must match that identity. Personal Chrome/Edge profiles and raw Chromium imports are not accepted. Profile deletion verifies ownership and every descendant, rejects symbolic links, and refuses the browser lifetime lock while a browser is running. Password saving is disabled for newly created profiles.

When a workspace closes, AgentGrid requests a graceful browser shutdown before releasing the profile lock. Repeated stop requests share the same cleanup operation. If graceful shutdown times out, AgentGrid stops its owned browser process tree. On Windows, after forced termination, the Master keeps the profile locked while checking that its files can be opened exclusively. It allows up to 90 seconds for sharing violations to clear. If a file remains locked, the workspace displays the failure and the profile manager stays closed. Close the workspace browser and reopen it once the lock clears. There is no need to close your personal browser or delete profile data.

The `profile.json` file contains the AgentGrid identity, display name, clean bookmarks and viewport dimensions. Files are written atomically through `PrivateFile`; on Unix the root and files are owner-only. Browser-managed session state remains inside the dedicated profile directory.

Owner import accepts at most 64 KiB of JSON using only these fields:

```json
{
  "bookmarks": ["https://example.com/docs", "http://127.0.0.1:8080/"],
  "width": 1280,
  "height": 800
}
```

All fields are optional; defaults are empty bookmarks and a 1280 by 800 viewport. Width and height must each be 240–2560 CSS pixels, matching the browser engine viewport bounds. At most 100 bookmark strings of 2048 characters each are accepted. URLs must use HTTPS, or HTTP with a loopback host; credentials, whitespace, backslashes, queries and fragments are rejected. Unknown fields, duplicate fields, cookies, credentials, extensions and arbitrary browser preferences are rejected.

Review parses and validates without changing storage. Import requires explicit owner consent for the exact unchanged preview returned by review. Editing the payload or destination clears consent in the owner interface. An import copies only bookmark and viewport preferences into the selected owned profile.
