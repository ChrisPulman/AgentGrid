// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Notebooks;

/// <summary>The isolated interpreter bridge to a Jupyter kernel.</summary>
internal static class NotebookBridge
{
    /// <summary>Uses only the Jupyter client protocol and forwards bounded plain text.</summary>
    internal const string Script = """
        import json, queue, subprocess, sys, unicodedata
        from jupyter_client import KernelManager

        limit = 32768
        manager = KernelManager(kernel_name=sys.argv[1])
        client = None
        try:
            manager.start_kernel(stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            client = manager.client()
            client.start_channels()
            client.wait_for_ready(timeout=75)
            process = getattr(getattr(manager, 'provisioner', None), 'process', None)
            if process is None or process.pid is None:
                raise RuntimeError('A local kernel process is required')
            print(json.dumps({'ready': True, 'pid': process.pid}), flush=True)
            for line in sys.stdin:
                source = json.loads(line)
                if not isinstance(source, str):
                    raise ValueError('Expected source text')
                ident = client.execute(source, allow_stdin=False, stop_on_error=True)
                parts = []
                size = 0
                truncated = False
                failed = False
                while True:
                    try:
                        message = client.get_iopub_msg(timeout=1)
                    except queue.Empty:
                        if not manager.is_alive():
                            raise RuntimeError('Kernel stopped')
                        continue
                    if message.get('parent_header', {}).get('msg_id') != ident:
                        continue
                    kind = message.get('msg_type')
                    content = message.get('content', {})
                    if kind == 'status' and content.get('execution_state') == 'idle':
                        break
                    text = ''
                    if kind == 'stream':
                        text = content.get('text', '')
                    elif kind in ('execute_result', 'display_data'):
                        text = content.get('data', {}).get('text/plain', '')
                    elif kind == 'error':
                        failed = True
                        text = '\n'.join(content.get('traceback', []))
                    if not isinstance(text, str):
                        continue
                    room = max(0, limit - size)
                    safe = []
                    for char in text:
                        if char not in '\n\t\r' and unicodedata.category(char) in ('Cc', 'Cf'):
                            continue
                        if len(safe) == room:
                            truncated = True
                            break
                        safe.append(char)
                    if safe:
                        parts.append(''.join(safe))
                        size += len(safe)
                while True:
                    try:
                        reply = client.get_shell_msg(timeout=1)
                    except queue.Empty:
                        if not manager.is_alive():
                            raise RuntimeError('Kernel stopped')
                        continue
                    if reply.get('parent_header', {}).get('msg_id') == ident:
                        break
                content = reply.get('content', {})
                failed = failed or content.get('status') != 'ok'
                count = content.get('execution_count') or 0
                result = ''.join(parts)
                if truncated:
                    result += '\n[Output truncated]'
                print(json.dumps({'output': result, 'count': count, 'failed': failed}, ensure_ascii=True), flush=True)
        finally:
            if client is not None:
                client.stop_channels()
            if manager.is_alive():
                manager.shutdown_kernel(now=True)
        """;
}
