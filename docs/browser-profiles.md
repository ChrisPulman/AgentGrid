# Dedicated browser profiles

AgentGrid stores each browser identity beneath the master's dedicated profile root in a directory named with its generated GUID. The `.agentgrid-profile` ownership marker must match that identity. Personal Chrome/Edge profiles and raw Chromium imports are not accepted. Profile deletion verifies ownership and every descendant, rejects symbolic links, and refuses the browser lifetime lock while a browser is running. Password saving is disabled for newly created profiles.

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
