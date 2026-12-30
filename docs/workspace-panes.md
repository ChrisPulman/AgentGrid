# Workspace panes

Select a project and choose **Workspace** below the conversation. Drag the upper divider to give the panes more height. Drag the middle divider to change the width of either group. A highlighted border marks the destination for new tabs. Click a group to activate it. When only the active group has tabs, it expands to fill the workspace. Select **Open other workspace group** beside the tab controls to bring back the empty group and open a file or terminal there. AgentGrid remembers the width split when you return to two groups.

Each group has a tab selector. Terminal tabs are numbered across both groups for the current project session. Choose a shell or CLI to see its name beside the number. Moving a terminal keeps its number, and quick open can find it by number or program name. **Pin** adds a star and protects a tab from closing. **Move** takes the same editor or terminal to the other group, keeping its current state. Unpin before closing. **Hide panes** keeps the tabs and any running shells alive.

Switching projects keeps each workspace running. Removing a project closes its workspace terminals. Save or revert any unsaved edits first. If you reopen the project, restored terminal tabs wait for you to press **Start**.

## Quick open

Use **Ctrl+P** (Command+P on macOS) or the search field. Type a partial local path, tab title or project name. Select a result with the arrow keys and Enter or double-click it. Escape returns to the active group.

| Shortcut | Action |
| --- | --- |
| Ctrl+Alt+Left or Right | Focus the corresponding group's tab selector |
| Ctrl+Alt+Shift+Left or Right | Move the current tab to that group and focus it |

Use Command in place of Ctrl and Option for Alt on macOS.

- **Files** open in an editor for the local copy of the selected project. Editing requires a connected local node with confirmed write permission and a writable file. Save checks the original bytes against disk and verifies write access again before replacing the file. A conflicting save keeps your edits. Copy any edits you want to keep before choosing Revert and Reload.
- **URLs** can be entered as complete HTTP or HTTPS addresses or found again by searching open tabs. The tab shows the address for review. **Open browser** launches the system browser. Addresses with credentials, queries or fragments cannot be stored.
- **Changes** lists changes from the selected project location. Choose a file and use **Read diff** to inspect its changes beside the conversation.
- **+ Terminal** adds a shell pane. If no project is selected, **+ Terminal** and **Changes** open the project picker first. Choose an existing project or open a folder on a connected computer, then press the workspace action again. Choose a shell or an installed agent CLI in the dropdown and press **Start** to launch it on the selected project host. Type directly in the live terminal. Press **Ctrl+Shift+T** to review the transcript and use **Terminal controls** beside the command input for arrows, Tab, Esc, Enter and terminal dimensions. These keys are sent directly without submitting the input draft. [Terminal consent and limits](project-terminals.md) apply here too.

## Edit local files

Choose **Files** to browse the local project. Open a folder to expand or collapse it. Enter a path relative to the project root, such as `src/example.cs`, and choose **New file** or **New folder**. Create parent folders first. To rename or move an item, select it and enter its new project-relative path. Existing destinations are protected. Open tabs follow successful moves.

**Find** searches saved text for literal, non-overlapping matches. Turn on **Match case** to distinguish uppercase and lowercase. Review the first matching line and match count for each file. **Replace in file** changes every occurrence in the selected file. **Replace all** applies to the reviewed files. An empty replacement deletes the matched text. Both actions ask for confirmation and save directly to disk.

The search examines up to 10,000 visible entries, about 32 million decoded characters and 500 matching files. Review the skipped count. Unreadable files are excluded. If files are skipped or a search hits its limit, only individual files can be replaced. Before writing, the Master checks all targets for unsaved edits, external changes and write access. It checks each file again when saving. Stopping or encountering a conflict during a batch leaves earlier saves in place and reports progress.

### Editor actions

- **Save options** lets you choose UTF-8 with or without a byte order mark, or UTF-16 LE or BE with a byte order mark. Choose LF, CRLF or CR to normalize line endings. **Preserve** keeps the line breaks in the buffer. Choose **Save** or press Ctrl+S (Command+S on macOS) in the editor to apply changes.
- **Format** updates the buffer for review. Strict JSON formatting preserves number spelling and duplicate keys. XML and MSBuild formatting preserves text content and adjusts markup whitespace. C# uses the local .NET SDK whitespace formatter on a temporary copy, independent of project settings. The temporary copy is removed after formatting.
- **Blame** shows Git attribution for the saved file, including uncommitted lines, up to 200 lines and 64 Ki characters. Choose it again to return to unsaved edits.
- Syntax highlighting covers common source and markup formats. Large buffers, unsupported formats, text selections and input method composition use plain text.

## Review documents and datasets

Open a file through **Files** or quick open. Text previews use the current buffer, including unsaved edits. Choose **Source** to return to the editor. Previewing never saves a file or adds it to a prompt.

| File | Action and scope |
| --- | --- |
| Markdown (.md, .markdown) | **Preview** renders headings, lists, quotations, tables and fenced Mermaid flowcharts. Links are inert. The preview supports 64 Ki characters, 1,000 lines and a table budget of 4,096 cells. |
| Mermaid (.mmd, .mermaid) | **Preview** draws native flowcharts and graphs in TD, TB, BT, LR or RL direction. Use simple labeled boxes, decisions, circles and connections. Other diagram types and directives are unsupported. The limit is 16,000 characters, 40 nodes and 80 edges. |
| HTML (.htm, .html) | **Preview** extracts readable text into a native selectable view. It discards attributes and active content. Scripts, links, styles and external resources are disabled. Input is limited to 1 MiB of UTF-8, with a displayed limit of 256 Ki characters or 10,000 tokens. |
| PNG, JPEG, GIF and WebP | **Preview** displays the first frame locally. Maximum 12 megapixels and 8,192 pixels on either side. |
| PDF, MP4, WebM, MP3, WAV and Ogg | **Preview in browser** opens a temporary snapshot in the system browser. Rendering and codecs depend on that browser. No player starts during layout restore. |

Binary assets are read-only and limited to 16 MiB per preview. They appear in file listings and quick open. Text replacement excludes them. Browser previews serve only the selected bytes at a random loopback address for up to 15 minutes. Keep that address private. Closing the workspace tab stops the server. Bytes already received by the browser can remain visible.

For Jupyter files, see [Notebook review and execution](notebooks.md). Opening a notebook never starts its kernel.

### Edit a CSV or TSV

Choose **Edit table**, then edit cells directly. **Previous** and **Next** page through records. Tab-separated files use tabs. CSV detects comma, semicolon or tab from the first 32 records. Review the displayed delimiter before editing. Quoted fields may contain delimiters, escaped double quotes and newlines. Formula-like text stays literal. Editing a missing cell extends that row.

Changes go into the source buffer. **Save** uses the original encoding and line endings by default, checks the original bytes again and refuses to overwrite an external edit. Unchanged fields keep their original quoting. The table supports up to 10,000 rows, 256 columns, 100,000 cells and 65,536 characters per field within the text file limit. Use **Source** to inspect malformed or unsupported records.

## Restore and limits

The Master stores each project's layout in its private profile. A restart restores visibility, dimensions, active group, selected tabs, pins and references. File tabs read the current version from disk. Missing files remain visible with an error. Restore never starts a shell, replays input or opens a web page. Save edits before quitting. Unsaved text and shell history are excluded from layout files.

Each group holds up to 32 tabs. The local file picker searches paths only, examining up to 10,000 entries and 16 directory levels with at most 200 matches. It handles common source and configuration files up to 1 MiB in UTF-8 or BOM-marked UTF-16. It skips links, generated folders, repository metadata and common credential names. These name checks cannot identify arbitrary secrets or interpret Git ignore rules. Check content before sharing it.
