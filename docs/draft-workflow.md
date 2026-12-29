# Drafts and replies

## Write a prompt

The Master styles Markdown in the prompt as you type. Delimiters stay editable. Try **Shift+Enter** for another line, use backticks for code or paste a Markdown document. Sent prompts and follow-ups render formatting in the conversation. Use **Copy Markdown** on your message to copy its original text.

Paste an HTTP or HTTPS address to create a Markdown autolink. Select a few words first to use them as the link label. Pasting a block of Markdown preserves the original text. AgentGrid prompt links still open for review.

Type **@** at the start of the prompt or after whitespace. Type to filter, use **↑** and **↓** to navigate and press **Enter** or **Tab** to choose. You can also click a result. **Escape** leaves your text as typed.

- **Files** attaches files. **Folder** inserts a local path without uploading the directory. **Project reference** appears when the project host is available.
- **Goal** enables goal mode. Select the Goal indicator again to turn it off. **Plan** inserts an editable request for a plan before changes.
- Skills and MCP servers come from your grid. Choosing one adds it to the task. Remove it with its chip.

Choosing a suggestion never sends the prompt.

## Save a draft

The composer’s **Drafts** menu keeps up to twelve drafts on this computer. **Stash current draft** copies the prompt, reviewed references, goal choice, budget and selected files before clearing the composer. Copies live in the Master’s private pasted-files directory. Each file can be up to 16 MB, with up to 32 files and 32 MB combined per draft. Retained prompts can contain up to 64 Ki characters and the metadata file is limited to 1 MB. The shelf removes expired entries when opened after seven days and rechecks retention before stashing or restoring. **Delete** removes the selected entry and its private copies.

**Restore** puts a draft in the composer for review. It validates the retained metadata and reads bounded snapshots of all retained files before changing current work. Selected files and their directory ancestors must be regular paths without links. The recognized macOS system aliases for `/tmp` and `/var` are normalized before this check. If the composer already contains work, it is stashed first. A full shelf prevents replacement so the current draft stays available. Restoring never starts a task. Temporary attachment copies are independent of shelf files, so deleting a shelf entry does not break a restored draft. Shared memory and cloud export consent must be selected again. Provider selections and tools follow the current workspace.

Paste or drop a link such as `agentgrid://prompt?text=Review%20the%20panels&expires=1798761600` to preview a prompt. The expiry is a Unix timestamp in seconds. Only the `text` and `expires` parameters are accepted. Links cannot select files, providers, tools or send actions. **Load prompt** requires an empty composer. The user must select **Start**, **Steer** or **Queue** to send. The menu also accepts a link directly. A slash-prefixed prompt loaded from a link starts in **Ordinary text** mode. Clear that option explicitly to run a command. There is no operating-system URI registration in this implementation.

## Provider commands

Type `/` in an idle conversation to see commands for the selected orchestrator. Filter by typing the first letters. Select a row to fill the draft, review any arguments, then press **Start** or **Send**. Selecting a suggestion never submits it. If the command is missing, the provider has changed or the task is still running, AgentGrid keeps the draft. Choose **Ordinary text** to include the slash text in a normal message. The choice stays with a stashed draft. A path such as `/home/me/file.txt` is ordinary text.

| Provider | Supported behavior |
| --- | --- |
| Local Claude Code | Commands advertised at initialization, including built-ins such as `/context`. The first user prompt starts with the slash command. |
| Local Codex | Select a listed skill to send a structured skill input. The node resolves the enabled skill path for the selected working directory. Missing or ambiguous skills fail before the provider thread opens. |
| Codex `/compact` | Continue a completed conversation on its original account. Use the command alone, without arguments, goals or attachments. The Master checks the resumed session, provider acknowledgement and completed compaction item and turn. |
| Agent Client Protocol | Commands the provider advertises through its available commands update. AgentGrid keeps the command in the first text block and supplies orchestration instructions separately. |
| Hosted jobs | No native command catalog. Ordinary task text remains available. |

Native commands run on the reviewed orchestrator. They cannot be queued, used for steering or silently reassigned to another account. Use the latest Master and node together. Command availability can change between provider discovery and execution. Interactive terminal-only commands may be unavailable in a provider's automation API.

## Question attachments

For a text question, **Include text file** reads a regular UTF-8 `.txt`, `.md` or `.csv` file of up to 12 KB. The preview is an immutable snapshot. Changing the source file does not change the answer being reviewed. The selected file is included as bounded reference text through the provider’s existing free-text answer channel. Permission requests cannot carry files. Binary files and native image attachments are not supported by this reply path. An unsupported selection preserves both the typed answer and the previous valid preview.

Reply-file previews expire after one hour. The Master checks the local project’s path restrictions before reading the selected file and again when sending. A denial or unreadable policy preserves the answer for editing. Sending also rechecks the expiry. Select the file again or remove it to continue, and then explicitly send the answer. These previews are kept in memory only while the question is open. The existing provider and task history may retain submitted answers according to their own policies.

`DraftWorkflowTests` covers file-copy ownership, restart retention, expiry, prompt-link rejection, explicit loading and preservation of answers after unsupported selections. `ProviderCommandTests` checks keyboard insertion in the running Master, command dispatch and unsupported drafts. The explicit `LiveHandoffTests.NativeProviderCommands` tests use signed-in local Claude Code and Codex accounts in an isolated project.
