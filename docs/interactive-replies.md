# Interactive replies

The desktop Master shows an **Untrusted interactive reply** card for completed HTML answers and supported MCP app results. Read **Text alternative** or inspect **HTML source** without starting a browser. Select **Open preview** to interact with a chart or form. **Close preview** ends the disposable browser session.

Treat everything inside the preview as untrusted. Never enter credentials or private data. A button drawn inside an app cannot approve an AgentGrid operation. Only the separate AgentGrid permission window can send an app tool request.

## Try a local chart

Ask the agent to return this fenced block in its answer.

~~~~markdown
```html
<h2>Passing checks</h2>
<label>Completed <input type="range" min="0" max="10" value="6"
  oninput="document.querySelector('meter').value=this.value"></label>
<meter min="0" max="10" value="6">6 out of 10</meter>
```
~~~~

The slider changes the meter locally. Fenced `html` and `mcp-app` blocks have no server identity or tool access. The latter accepts an HTML document or a JSON envelope containing `content` or `contents` with an HTML resource. Incomplete blocks and unsupported envelopes remain inert. Only completed agent answers are eligible.

## Shared MCP applications

Register a stateless server in the project's shared tools and grant only the tools needed. The node recognizes embedded HTML resources in granted tool results. For a tool advertising `_meta.ui.resourceUri` during discovery, it can also read the matching `ui://` resource from that same server. Serve the resource with `text/html;profile=mcp-app`. Return a useful text item alongside the app for people using assistive technology. Use structured result data for dynamic chart values.

The host supports the [MCP Apps](https://modelcontextprotocol.io/extensions/apps/overview) initialization exchange for protocol `2026-01-26`, inline display, an empty tool-input notification, tool-result notifications and individually reviewed `tools/call` requests. Bundle script and styling inline. The host does not forward provider input secrets, external links, resource requests from the iframe, arbitrary host commands or clipboard operations.

1. A server-backed application can propose one tool request at a time. AgentGrid shows the project, registered server, tool and arguments in a native dialog.
2. Choose an online paired host with a folder for the active project. **Deny** is the default. Closing the dialog grants nothing.
3. **Allow once** authorizes that exact request. The node checks owner consent, project policy, configured server, grant revision and tool allowlist. The app cannot choose a network endpoint. Authorization is checked again during dispatch. Revoking a grant cannot undo an upstream action already performed.

## Isolation and limits

Each preview starts an installed Chrome, Edge or Chromium browser with a new profile. It never reuses a workspace or personal browser. Content runs inside a sandboxed opaque-origin iframe. Offline network settings, request interception and content security policy restrict navigation and resource loads. Downloads, file selection, clipboard operations and popups are disabled. The Master displays rendered pixels and forwards bounded input. Interactive content cannot style the trusted controls around the preview.

The Master admits two live previews at a time. Each runs for up to five minutes with a 760 × 420 viewport and up to eight tool proposals. The transcript bounds each reply field to 64 KiB of UTF-8. Shared tool capture is limited to four attempts and a combined 64 KiB per turn. Projects with large apps, external dependencies or unsupported browser features should provide a useful text representation. A missing browser or renderer failure leaves the alternative available.

Conversation history can retain reply HTML and tool data. Opening history does not start the preview. The isolated browser profile is temporary. Treat retained reply content with the same care as the rest of the transcript.
