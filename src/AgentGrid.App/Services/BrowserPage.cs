// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Contains the small-screen browser client without third-party resources or persistent credentials.</summary>
internal static class BrowserPage
{
    /// <summary>The sign-in shell.</summary>
    internal const string Html = """
        <!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>AgentGrid task companion</title><link rel="stylesheet" href="/app.css"><script src="/app.js" defer></script>
        <main><h1>AgentGrid task companion</h1><p>Access expires after 30 minutes. Review each action before sending it.</p>
        <form id="login"><label for="secret">Desktop access secret</label><input id="secret" type="password" autocomplete="off" required>
        <button>Connect</button></form><button id="refresh" hidden>Refresh task</button><button id="forget" hidden>Forget secret</button>
        <p id="status" role="status" aria-live="polite"></p><section id="task" aria-label="Shared task"></section></main></html>
        """;

    /// <summary>Uses credentials only in memory and sends actions only on deliberate form submission.</summary>
    internal const string Script = """
        'use strict';
        let secret = '';
        const task = document.getElementById('task'), status = document.getElementById('status');
        async function refresh() {
          task.replaceChildren(); status.textContent = 'Reading task…';
          try {
            const response = await fetch('/state', {headers: {Authorization: secret}, cache: 'no-store'});
            if (!response.ok) throw new Error('Access expired or was revoked. Ask the desktop user for a new session.');
            task.innerHTML = await response.text(); status.textContent = 'Current snapshot. Actions expire in 60 seconds.';
          } catch (error) { status.textContent = error.message; }
        }
        document.getElementById('login').addEventListener('submit', event => {
          event.preventDefault(); secret = document.getElementById('secret').value;
          document.getElementById('secret').value = '';
          document.getElementById('refresh').hidden = false; document.getElementById('forget').hidden = false; refresh();
        });
        document.getElementById('refresh').addEventListener('click', refresh);
        document.getElementById('forget').addEventListener('click', () => {
          secret = ''; task.replaceChildren(); status.textContent = 'Secret forgotten. Desktop revocation ends access for every browser.';
        });
        task.addEventListener('submit', async event => {
          event.preventDefault(); const form = event.target;
          if (!confirm('Send this action to the shared task?')) return;
          const body = new URLSearchParams(new FormData(form));
          task.querySelectorAll('button').forEach(button => button.disabled = true);
          try {
            const response = await fetch('/action', {method: 'POST', headers: {Authorization: secret, 'Content-Type': 'application/x-www-form-urlencoded'}, body});
            status.textContent = await response.text();
            if (!response.ok) status.textContent = 'Action rejected. Refresh and review current task state.';
          } catch { status.textContent = 'Connection lost. Delivery is uncertain. Refresh and review before acting again.'; }
        });
        window.addEventListener('online', () => {task.replaceChildren(); status.textContent = 'Connection restored. Refresh and review current state.';});
        window.addEventListener('offline', () => {task.replaceChildren(); status.textContent = 'Offline. Refresh after reconnecting.';});
        """;

    /// <summary>Uses system themes, visible keyboard focus and wrapping on narrow screens.</summary>
    internal const string Style = """
        :root {color-scheme:light dark;font:16px system-ui} main {max-width:48rem;margin:auto;padding:1rem}
        input,textarea,button {font:inherit;padding:.7rem;margin:.4rem 0;max-width:100%;box-sizing:border-box}
        input,textarea,label {display:block;width:100%} button {min-height:44px} form {margin:1rem 0;padding:1rem;border:1px solid GrayText}
        pre {white-space:pre-wrap;overflow-wrap:anywhere} :focus-visible {outline:3px solid Highlight;outline-offset:3px}
        h1,h2,p {overflow-wrap:anywhere} fieldset {margin:1rem 0} textarea {min-height:5rem}
        """;
}
