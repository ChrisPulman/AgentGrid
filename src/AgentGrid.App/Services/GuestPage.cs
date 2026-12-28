// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Contains the responsive, memory-only guest collaboration client.</summary>
internal static class GuestPage
{
    /// <summary>The guest sign-in shell and collaboration workspace.</summary>
    internal const string Html = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <meta name="referrer" content="no-referrer"><title>AgentGrid · Guest workspace</title>
        <link rel="stylesheet" href="/app.css"><script src="/app.js" defer></script></head><body>
        <main><header><span class="brand">AGENTGRID <span class="badge">GUEST</span></span><h1>Conversation review</h1>
        <p>Read the shared history and suggest a change. The owner decides what reaches the agent.</p></header>
        <section class="panel" aria-labelledby="access-title"><h2 id="access-title">Your invitation</h2>
        <form id="login"><label for="secret">Invitation secret</label><div class="connect-row">
        <input id="secret" type="password" autocomplete="off" spellcheck="false" required placeholder="Paste your invitation secret">
        <button>Connect</button></div></form>
        <div class="toolbar"><button id="refresh" type="button" hidden>Refresh preview</button><button id="forget" class="secondary" type="button" hidden>Leave workspace</button></div>
        <p id="status" role="status" aria-live="polite">Open your invitation link or enter its secret to connect.</p></section>
        <section id="task" class="panel" aria-label="Shared workspace" hidden></section>
        <footer>Private guest access · One optional attachment, up to 256 KiB · Messages up to 4,000 characters</footer></main></body></html>
        """;

    /// <summary>Refreshes action tickets while preserving drafts and keeps credentials out of persistent storage.</summary>
    internal const string Script = """
        'use strict';
        let secret = location.hash.slice(1);
        history.replaceState(null, '', location.pathname + location.search);
        const task = document.getElementById('task'), status = document.getElementById('status');
        const login = document.getElementById('login'), refreshButton = document.getElementById('refresh');
        const forget = document.getElementById('forget');
        let busy = false, generation = 0;
        function leave(message) {
          generation++; secret = ''; task.replaceChildren(); task.hidden = true;
          document.getElementById('secret').value = ''; login.hidden = false;
          refreshButton.hidden = true; forget.hidden = true; status.textContent = message;
        }
        function check(response) {
          if ([401, 403, 410].includes(response.status)) {
            leave('This invitation expired or was revoked. Ask the owner for a new invitation.');
            throw new Error('This invitation is no longer available.');
          }
          if (!response.ok) throw new Error(response.status === 409
            ? 'The shared state changed or the ticket expired. Refresh the preview and review before sending again.'
            : 'The request was declined. Review your contribution and try again.');
        }
        async function snapshot() {
          const current = generation;
          const response = await fetch('/state', {headers: {Authorization: secret}, cache: 'no-store', credentials: 'omit', redirect: 'error'});
          if (current !== generation) throw new Error('The connection changed. Connect again to continue.');
          check(response);
          const html = await response.text();
          if (current !== generation) throw new Error('The connection changed.');
          return new DOMParser().parseFromString(html, 'text/html');
        }
        function safePreview(source) {
          const allowed = new Set(['SECTION','ARTICLE','DIV','SPAN','H1','H2','H3','H4','P','PRE','CODE','STRONG','EM','UL','OL','LI','DL','DT',
            'DD','BR','HR','FORM','LABEL','INPUT','TEXTAREA','BUTTON','SMALL',
            'FIELDSET','LEGEND','TABLE','THEAD','TBODY','TR','TH','TD']);
          function copy(node) {
            if (node.nodeType === Node.TEXT_NODE) return document.createTextNode(node.textContent);
            if (node.nodeType !== Node.ELEMENT_NODE || !allowed.has(node.tagName)) return document.createDocumentFragment();
            const element = document.createElement(node.tagName.toLowerCase());
            for (const name of ['id','for','name','type','value','aria-label','placeholder']) {
              if (node.hasAttribute(name)) element.setAttribute(name, node.getAttribute(name));
            }
            if (element.tagName === 'INPUT') {
              if (element.name === 'ticket') element.type = 'hidden';
              else if (element.name === 'attachment') { element.type = 'file'; element.removeAttribute('value'); }
              else return document.createDocumentFragment();
            }
            if (element.tagName === 'TEXTAREA') element.maxLength = 4000;
            if (element.tagName === 'BUTTON') element.type = 'submit';
            for (const child of node.childNodes) element.append(copy(child));
            return element;
          }
          const result = document.createDocumentFragment();
          for (const node of source.body.childNodes) result.append(copy(node));
          return result;
        }
        async function refresh() {
          if (busy || !secret) return;
          busy = true; refreshButton.disabled = true; status.textContent = 'Reading the shared preview…';
          const draft = task.querySelector('textarea[name="message"]')?.value;
          const attachment = task.querySelector('input[name="attachment"]')?.files;
          try {
            const source = await snapshot();
            task.replaceChildren(safePreview(source)); task.hidden = false;
            if (draft !== undefined && task.querySelector('textarea[name="message"]')) task.querySelector('textarea[name="message"]').value = draft;
            if (attachment?.length && task.querySelector('input[name="attachment"]')) task.querySelector('input[name="attachment"]').files = attachment;
            login.hidden = true; refreshButton.hidden = false; forget.hidden = false;
            status.textContent = 'Preview updated. Contributions are sent to the owner for review.';
          } catch (error) { status.textContent = error.message; }
          finally { busy = false; refreshButton.disabled = false; }
        }
        login.addEventListener('submit', event => {
          event.preventDefault(); generation++; secret = document.getElementById('secret').value;
          document.getElementById('secret').value = ''; refresh();
        });
        refreshButton.addEventListener('click', refresh);
        forget.addEventListener('click', () => leave('You left the workspace. The invitation secret has been cleared.'));
        task.addEventListener('submit', async event => {
          event.preventDefault();
          if (busy || !secret) return;
          const form = event.target, message = form.querySelector('textarea[name="message"]')?.value || '';
          const files = form.querySelector('input[name="attachment"]')?.files;
          if (message.length > 4000 || files?.length > 1 || (files?.[0]?.size || 0) > 262144) {
            status.textContent = 'Use up to 4,000 characters and one attachment no larger than 256 KiB.'; return;
          }
          if (!message.trim() && !files?.length) { status.textContent = 'Write a message or choose an attachment first.'; return; }
          busy = true; refreshButton.disabled = true;
          form.querySelectorAll('input,textarea,button').forEach(control => control.disabled = true);
          const current = generation;
          try {
            let content = '';
            if (files?.length) {
              const bytes = new Uint8Array(await files[0].arrayBuffer());
              let binary = ''; for (const byte of bytes) binary += String.fromCharCode(byte);
              content = btoa(binary);
            }
            status.textContent = 'Refreshing access and sending to the owner…';
            const source = await snapshot(), ticket = source.querySelector('input[name="ticket"]')?.value;
            if (!ticket) throw new Error('Contributions are currently unavailable. Refresh the preview.');
            if (current !== generation || !secret) return;
            const body = new URLSearchParams({ticket, message, filename: files?.[0]?.name || '', content});
            const response = await fetch('/action', {method: 'POST',
              headers: {Authorization: secret, 'Content-Type': 'application/x-www-form-urlencoded'},
              body, credentials: 'omit', redirect: 'error'});
            if (current !== generation) return;
            check(response);
            form.reset(); status.textContent = 'Reply sent to the owner for review.';
          } catch (error) {
            status.textContent = error instanceof TypeError
              ? 'Connection lost. Delivery may be uncertain. Check with the owner before sending again.' : error.message;
          } finally {
            busy = false; refreshButton.disabled = false;
            form.querySelectorAll('input,textarea,button').forEach(control => control.disabled = false);
            status.scrollIntoView({block: 'nearest'});
          }
        });
        window.addEventListener('offline', () => { status.textContent = 'You are offline. Your draft stays here until you leave or close this page.'; });
        window.addEventListener('online', () => { status.textContent = 'Connection restored. Refresh the preview before continuing.'; });
        if (secret) refresh();
        """;

    /// <summary>Provides accessible responsive layout with native dark mode and keyboard focus.</summary>
    internal const string Style = """
        :root{
        color-scheme:light dark;
        font:16px/1.6 system-ui,-apple-system,BlinkMacSystemFont,"Segoe UI",sans-serif;
        --bg:#f3f5f9;
        --panel:#fff;
        --ink:#1b263b;
        --muted:#536079;
        --line:#dbe1eb;
        --accent:#405bd8;
        --soft:#eef1fd}

        *{
        box-sizing:border-box}
        body{
        margin:0;
        background:var(--bg);
        color:var(--ink)}
        main{
        max-width:920px;
        margin:auto;
        padding:clamp(1.2rem,5vw,3rem)}
        header{
        padding:.5rem 0 1.5rem}
        .brand{
        font-size:.8rem;
        font-weight:800;
        letter-spacing:.14em}
        .badge{
        display:inline-block;
        margin-left:.6rem;
        border:1px solid var(--line);
        border-radius:5rem;
        padding:.1rem .6rem;
        color:var(--accent);
        font-size:.65rem;
        vertical-align:middle}
        h1{
        max-width:680px;
        font-size:clamp(2rem,5vw,3.15rem);
        line-height:1.15;
        letter-spacing:-.04em;
        margin:1.2rem 0}
        h2{
        font-size:1.2rem;
        margin:0 0 .8rem}
        header p,footer{
        color:var(--muted)}
        header p{
        max-width:640px}
        .panel{
        background:var(--panel);
        border:1px solid var(--line);
        border-radius:1rem;
        padding:clamp(1rem,4vw,2rem);
        margin-bottom:1.2rem;
        box-shadow:0 4px 20px #16254a05}
        label{
        display:block;
        font-weight:600;
        font-size:.9rem;
        margin:.7rem 0 .35rem}
        .connect-row{
        display:flex;
        gap:.75rem;
        align-items:center}
        input,textarea,button{
        font:inherit}
        input,textarea{
        min-width:0;
        max-width:100%;
        width:100%;
        padding:.75rem;
        border:1px solid var(--line);
        border-radius:.5rem;
        background:var(--panel);
        color:var(--ink)}
        textarea{
        min-height:9rem;
        resize:vertical}
        input[type=file]{
        font-size:.9rem}
        button{
        min-height:46px;
        border:1px solid transparent;
        border-radius:.5rem;
        background:var(--accent);
        color:#fff;
        font-weight:650;
        padding:.65rem 1.1rem;
        cursor:pointer;
        white-space:normal}
        button:hover{
        filter:brightness(.94)}
        button:disabled{
        opacity:.55;
        cursor:wait}
        .secondary{
        background:transparent;
        color:var(--ink);
        border-color:var(--line)}
        .toolbar{
        display:flex;
        gap:.7rem;
        flex-wrap:wrap}
        .toolbar:has(button:not([hidden])){
        margin-top:.6rem}
        #status{
        font-size:.9rem;
        color:var(--muted);
        margin-bottom:0}
        #task form{
        border-top:1px solid var(--line);
        padding-top:1rem;
        margin-top:1.5rem}
        #task form button{
        margin-top:1rem}
        pre{
        white-space:pre-wrap;
        padding:1rem;
        background:var(--soft);
        border-radius:.5rem}
        p,h1,h2,h3,pre,li,td{
        overflow-wrap:anywhere}
        fieldset{
        border:1px solid var(--line);
        border-radius:.5rem}
        table{
        width:100%;
        border-collapse:collapse}
        th,td{
        text-align:left;
        padding:.5rem;
        border-bottom:1px solid var(--line)}
        footer{
        font-size:.78rem;
        padding:.5rem .2rem}
        :focus-visible{
        outline:3px solid var(--accent);
        outline-offset:3px}
        [hidden]{
        display:none!important}

        @media(max-width:520px){
        .connect-row{
        flex-direction:column;
        align-items:stretch}
        .toolbar button{
        flex:1}
        main{
        padding:1rem}
        header{
        padding-top:1rem}
        }

        @media(prefers-color-scheme:dark){
        :root{
        --bg:#101723;
        --panel:#182131;
        --ink:#e7edf8;
        --muted:#aab7ce;
        --line:#334057;
        --accent:#8097ff;
        --soft:#202d45}
        button{
        color:#101723}
        .secondary{
        color:var(--ink)}
        }

        """;
}
