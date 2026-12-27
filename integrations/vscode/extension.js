'use strict';
const vscode = require('vscode');
const http = require('http');
const fs = require('fs');
const path = require('path');

function activate(context) {
    let last;
    const pending = new Set();
    const normalize = value => process.platform === 'win32' ? value.toLowerCase() : value;
    const canonical = value => normalize(fs.realpathSync(value));
    async function token() {
        let secret = await context.secrets.get('bridge-token');
        if (!secret) {
            secret = await vscode.window.showInputBox({ title: 'AgentGrid local bridge token', password: true, ignoreFocusOut: true, validateInput: value => value.length < 32 ? 'Enter at least 32 characters' : undefined });
            if (secret) await context.secrets.store('bridge-token', secret);
        }
        if (!secret) throw new Error('No local bridge token was entered.');
        return secret;
    }
    async function request(route, body, onFrame, cancellation) {
        const secret = await token();
        return new Promise((resolve, reject) => {
            const data = body ? JSON.stringify(body) : undefined;
            const req = http.request({ hostname: '127.0.0.1', port: vscode.workspace.getConfiguration('agentgrid').get('port'), path: route, agent: false,
                method: body ? 'POST' : 'GET', headers: { Authorization: `Bearer ${secret}`, ...(data ? { 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(data) } : {}) } }, res => {
                res.setEncoding('utf8');
                let text = '';
                res.on('data', chunk => {
                    text += chunk;
                    if (text.length > 2 * 1024 * 1024) return req.destroy(new Error('Bridge response exceeds the limit.'));
                    if (onFrame && res.statusCode === 200) {
                        let end;
                        while ((end = text.indexOf('\n')) >= 0) {
                            const line = text.slice(0, end); text = text.slice(end + 1);
                            try { onFrame(JSON.parse(line)); } catch (error) { req.destroy(error); }
                        }
                    }
                });
                res.on('end', () => {
                    if (res.statusCode !== 200) {
                        let problem;
                        try { problem = JSON.parse(text).problem; } catch (_) { /* Status is sufficient. */ }
                        return reject(new Error(problem || `Local bridge returned ${res.statusCode}. Check token, port and project mapping.`));
                    }
                    try { resolve(onFrame ? undefined : JSON.parse(text)); } catch (error) { reject(error); }
                });
                res.on('error', reject);
            });
            pending.add(req);
            const subscription = cancellation?.onCancellationRequested(() => req.destroy(new Error('Progress stopped. The grid task continues.')));
            req.on('close', () => { pending.delete(req); subscription?.dispose(); });
            req.on('error', reject);
            req.setTimeout(45000, () => req.destroy(new Error('Bridge timed out. Check AgentGrid before retrying.')));
            req.end(data);
        });
    }
    async function send() {
        if (!vscode.workspace.isTrusted) throw new Error('Trust the workspace before sending context.');
        const editor = vscode.window.activeTextEditor;
        if (!editor || editor.document.uri.scheme !== 'file') throw new Error('Save the document inside a local project first.');
        const document = editor.document;
        const version = document.version;
        const selection = editor.selection;
        const text = document.getText(selection);
        if (!text || text.length > 131072) throw new Error('Select between 1 and 131072 characters.');
        const workspace = vscode.workspace.getWorkspaceFolder(document.uri);
        if (!workspace || workspace.uri.scheme !== 'file') throw new Error('Open the local project folder first.');
        const root = canonical(workspace.uri.fsPath);
        const catalog = await request('/catalog');
        const matches = catalog.projects.filter(project => canonical(project.root) === root);
        if (!matches.length) throw new Error('No exact local host and project mapping matches this workspace. Add its folder in AgentGrid.');
        const chosen = await vscode.window.showQuickPick(matches.map(project => ({ label: project.name, description: `${project.hostId} / ${project.projectId}`, project })), { title: 'AgentGrid project and local host', ignoreFocusOut: true });
        if (!chosen) return;
        const project = chosen.project;
        const relative = path.relative(workspace.uri.fsPath, document.uri.fsPath).split(path.sep).join('/');
        if (relative.startsWith('../') || path.isAbsolute(relative)) throw new Error('The file is outside the matched project.');
        const task = await vscode.window.showQuickPick([{ label: 'New task', taskId: '00000000-0000-0000-0000-000000000000' }, ...catalog.tasks.filter(item => item.projectId === project.projectId).map(item => ({ label: item.title, description: item.taskId, taskId: item.taskId }))], { title: 'AgentGrid target task', ignoreFocusOut: true });
        if (!task) return;
        const prompt = await vscode.window.showInputBox({ title: 'AgentGrid task instruction', ignoreFocusOut: true, validateInput: value => !value.trim() || value.length > 16384 ? 'Enter 1 to 16384 characters' : undefined });
        if (!prompt) return;
        const source = `[Editor source ${relative}#L${selection.start.line + 1} | ${document.isDirty ? 'unsaved snapshot' : 'saved snapshot'}]\n${text}\n[End of editor source]`;
        const preview = await vscode.workspace.openTextDocument({ content: `${prompt}\n\n${source}`, language: 'plaintext' });
        await vscode.window.showTextDocument(preview, { preview: true });
        const confirm = await vscode.window.showInformationMessage(`Send this preview to ${project.name} on host ${project.hostId}, ${task.label}? Unsaved text is a snapshot. AgentGrid approvals still apply.`, { modal: true }, 'Send');
        if (confirm !== 'Send') return;
        if (!vscode.workspace.isTrusted || document.version !== version) throw new Error('The document or workspace trust changed. Preview the selection again.');
        const reply = await request('/context', { ...project, path: relative, firstLine: selection.start.line + 1, text, prompt, taskId: task.taskId, isDirty: document.isDirty, isTrusted: true });
        await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: 'AgentGrid task', cancellable: true }, async (progress, cancellation) => {
            let active = true;
            while (active && !cancellation.isCancellationRequested) {
                await request(`/progress?task=${encodeURIComponent(reply.taskId)}`, undefined, frame => {
                    active = frame.isActive;
                    last = { project, frame };
                    progress.report({ message: frame.state });
                }, cancellation);
            }
        });
        if (last?.frame.changes.length) {
            if (await vscode.window.showInformationMessage('AgentGrid task finished. Current working tree changes may include earlier edits.', 'Open changed file') === 'Open changed file') await openChange();
        }
    }
    async function openChange() {
        if (!vscode.workspace.isTrusted || !last) throw new Error('No trusted task progress is available. Send a selection first.');
        const change = await vscode.window.showQuickPick(last.frame.changes.map(item => ({ label: item.path, description: `Line ${item.line}`, item })), { title: 'AgentGrid working tree changes' });
        if (!change) return;
        const root = canonical(last.project.root);
        const file = path.resolve(last.project.root, change.item.path);
        if (!canonical(file).startsWith(root + path.sep)) throw new Error('The changed file is outside the matched local project.');
        const document = await vscode.workspace.openTextDocument(vscode.Uri.file(file));
        const editor = await vscode.window.showTextDocument(document);
        const position = new vscode.Position(Math.min(Math.max(change.item.line - 1, 0), document.lineCount - 1), 0);
        editor.selection = new vscode.Selection(position, position);
        editor.revealRange(new vscode.Range(position, position));
    }
    const safe = action => async () => { try { await action(); } catch (error) { await vscode.window.showErrorMessage(`AgentGrid ${error.message}`); } };
    context.subscriptions.push(vscode.commands.registerCommand('agentgrid.sendContext', safe(send)), vscode.commands.registerCommand('agentgrid.openChange', safe(openChange)),
        vscode.commands.registerCommand('agentgrid.setToken', safe(async () => { await context.secrets.delete('bridge-token'); await token(); })),
        { dispose() { for (const req of pending) req.destroy(); } });
}
module.exports = { activate };
