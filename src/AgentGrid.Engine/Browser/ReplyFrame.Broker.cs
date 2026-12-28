// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Browser;

/// <summary>Contains the trusted reply message broker.</summary>
internal static partial class ReplyFrame
{
    /// <summary>Only the direct opaque child can submit a bounded JSON-RPC tool request.</summary>
    private const string Broker = """
        ((html, toolResult, tools) => {
          'use strict';
          const frame = document.getElementById('reply');
          let initialized = false, ready = false, pending = null, taken = false, count = 0, epoch = performance.now();
          const object = x => x !== null && typeof x === 'object' && !Array.isArray(x);
          const validId = x => typeof x === 'string' ? x.length <= 256 : typeof x === 'number' && Number.isSafeInteger(x);
          const send = x => frame.contentWindow.postMessage(x, '*');
          const error = (id, code, message) => send({jsonrpc:'2.0', id, error:{code,message}});
          Object.defineProperty(globalThis, 'takeRequest', {value: () => {
            if (!pending || taken) return '';
            taken = true;
            return JSON.stringify(pending);
          }});
          Object.defineProperty(globalThis, 'answerRequest', {value: response => {
            if (!pending || !taken || !object(response) || response.jsonrpc !== '2.0' || response.id !== pending.id) return false;
            if (Object.hasOwn(response,'result') === Object.hasOwn(response,'error')) return false;
            if (Object.hasOwn(response,'error') && (!object(response.error) || !Number.isInteger(response.error.code) || typeof response.error.message !== 'string')) return false;
            let encoded;
            try { encoded = JSON.stringify(response); } catch { return false; }
            if (encoded.length > 1048576) return false;
            pending = null; taken = false;
            send(JSON.parse(encoded));
            return true;
          }});
          addEventListener('message', event => {
            if (event.source !== frame.contentWindow) return;
            const now = performance.now();
            if (now - epoch >= 1000) { epoch = now; count = 0; }
            if (++count > 32) return;
            const m = event.data;
            if (!object(m) || m.jsonrpc !== '2.0' || typeof m.method !== 'string') return;
            let encoded;
            try { encoded = JSON.stringify(m); } catch { return; }
            if (encoded.length > 65536) return;
            const request = Object.hasOwn(m,'id');
            if (request && !validId(m.id)) return;
            if (m.method === 'ui/initialize' && request) {
              if (initialized) { error(m.id,-32600,'Already initialized'); return; }
              if (!object(m.params) || m.params.protocolVersion !== '2026-01-26') { error(m.id,-32602,'Unsupported protocol version'); return; }
              initialized = true;
              send({jsonrpc:'2.0',id:m.id,result:{protocolVersion:'2026-01-26',hostInfo:{name:'AgentGrid',version:'1.0.0'},
                hostCapabilities:tools ? {serverTools:{}} : {},hostContext:{theme:'light',displayMode:'inline'}}});
              return;
            }
            if (m.method === 'ui/notifications/initialized' && !request && initialized && !ready) {
              ready = true;
              send({jsonrpc:'2.0',method:'ui/notifications/tool-input',params:{arguments:{}}});
              if (object(toolResult)) send({jsonrpc:'2.0',method:'ui/notifications/tool-result',params:toolResult});
              return;
            }
            if (!request) return;
            if (m.method !== 'tools/call' || !tools) { error(m.id,-32601,'Method not available'); return; }
            if (!ready) { error(m.id,-32600,'Initialize first'); return; }
            if (pending) { error(m.id,-32000,'A tool request is already pending'); return; }
            if (!object(m.params) || typeof m.params.name !== 'string' || !m.params.name.length || m.params.name.length > 256
              || (m.params.arguments !== undefined && !object(m.params.arguments))) {
              error(m.id,-32602,'Invalid tool arguments'); return;
            }
            pending = JSON.parse(encoded); taken = false;
          });
          frame.srcdoc = html;
        })
        """;
}
