# Keyboard and accessibility

Open **Settings → General → Keyboard and accessibility**. Review the three tabs, then select **Save changes**. **Cancel** leaves the original settings in place. **Reset all to defaults** stages a reset of every shortcut, reading preference and environment theme override. The General theme, host pairings and tasks are preserved.

## Close a dialog

For informational and configuration windows such as Updates, Teams, Effective settings and Diagnostics, use the window’s standard close control or press **Esc**. An open menu or editor can consume Esc first. An operation that must finish before closing still protects its window. **Cancel operation** stops the work itself. Editors that stage changes keep an explicit **Cancel** or **Leave unchanged** choice.

In the prompt, press **Ctrl+Shift+O** (**⌘+Shift+O** on macOS) to reveal secondary tools and focus Drafts. Press it again to return to your draft. In the Memory search field, press **Enter** to run the search and continue typing.

## Navigate the Master

On macOS the default primary modifier is Command, shown as `Meta` in the editor. On Windows and Linux it is Ctrl.

| Default | Action |
| --- | --- |
| F6 or Shift+F6 | Move forward or backward through the task list, conversation, prompt, details and quick open |
| Ctrl+Alt+T | Open the task list |
| Ctrl+Alt+R | Focus the orchestrator and worker cards in the current conversation |
| Ctrl+Alt+C | Focus the composer |
| Ctrl+Alt+D | Focus the active details tab |
| Ctrl+P | Search files, tabs, URLs and workspaces |
| Ctrl+Alt+Left or Right | Focus a workspace group |
| Ctrl+Alt+Shift+Left or Right | Move the current tab between workspace groups |
| Ctrl+N | Start a task |
| Ctrl+J | Pin or collapse the task panel |
| Ctrl+, | Open Settings |

Use Tab and Shift+Tab for individual controls. Arrow keys move within lists and tabs. Use Escape to leave Settings. The Master tries to return focus to the previous control, then falls back to the composer if that control is gone. Workspace commands stay inactive during confirmation, Settings and inbox interactions.

Type a gesture in the command field, for example `Ctrl+Shift+K`, `F8` or `Ctrl+OemComma`. Clear it to remove the shortcut. Save checks for duplicate assignments and reserved typing, editing and navigation keys. Your operating system, keyboard layout or assistive software may intercept other shortcuts before AgentGrid receives them. Choose another gesture if that happens.

## Reading and motion

Choose **Off**, **Polite** or **Assertive** for new tool calls in the selected conversation. Polite requests a pause in screen reader speech. Assertive requests immediate speech. The screen reader decides how to present the announcement. The announcement omits tool arguments and output. Opening existing history seeds the activity count silently.

Turn off typesetting to read literal math delimiters. See [supported mathematics](math.md) for syntax and fallback behavior. **Reduce motion** disables control transitions and replaces animated progress bars with static indicators. It does not stop video, external browser content or remote applications.

## Environment themes

Select a workspace before opening preferences, or open a task to configure its orchestrator computer. **Inherit** uses the next applicable theme. **System** follows the OS even when a different desktop default is set. The active task's orchestrator takes precedence over the workspace, then the General theme applies. Preferences are local to this Master profile.

If the keyboard and accessibility section of an otherwise readable settings file is invalid, the Master uses defaults and shows a recovery notice in General. Review the defaults and save to replace the invalid section.
