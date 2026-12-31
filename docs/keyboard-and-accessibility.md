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

When a file editor or an editable table has focus, **Ctrl+S** or **Command+S** saves that file. On a focused task row, **F2** renames the task. These actions take priority over customized global shortcuts while you work in the corresponding control. Elsewhere the same keys can still run your assigned command.

Use Tab and Shift+Tab for individual controls. Arrow keys move within lists and tabs. Use Escape to leave Settings. The Master tries to return focus to the previous control, then falls back to the composer if that control is gone. Workspace commands stay inactive during confirmation, Settings and inbox interactions.

Type a gesture in the command field, for example `Ctrl+Shift+K`, `F8` or `Ctrl+OemComma`. Clear it to remove the shortcut. Save checks for duplicate assignments and reserved typing, editing and navigation keys. Your operating system, keyboard layout or assistive software may intercept other shortcuts before AgentGrid receives them. Choose another gesture if that happens.

## Reading and motion

Choose **Off**, **Polite** or **Assertive** for new tool calls in the selected conversation. Polite requests a pause in screen reader speech. Assertive requests immediate speech. The screen reader decides how to present the announcement. The announcement omits tool arguments and output. Opening existing history seeds the activity count silently.

Turn off typesetting to read literal math delimiters. See [supported mathematics](math.md) for syntax and fallback behavior. **Reduce motion** disables control transitions and replaces animated progress bars with static indicators. It does not stop video, external browser content or remote applications.

## Verify Orca on Linux

**Known limitation.** On Fedora 45 with Orca 51.1 and Avalonia 12.2.2, keyboard focus moves between controls, but Orca can ignore the Master. Its accessibility tree reports no desktop parent for the application. Changing the tool announcement setting does not repair this. Follow [AgentGrid #224](https://github.com/ChrisPulman/AgentGrid/issues/224) for verification of the [Avalonia parent fix](https://github.com/AvaloniaUI/Avalonia/issues/22697) and [window focus events](https://github.com/AvaloniaUI/Avalonia/issues/23188).

### Test a build

1. The current Linux Master needs an X display. On a Wayland desktop, start the Master in a session with XWayland available. Record the AgentGrid revision, Avalonia version, distribution, Orca version and display backend. Use `xwininfo` and select the Master window to confirm it is an X client. On a Wayland desktop, record this as XWayland. A successful launch through XWayland does not verify native Wayland. [Native Wayland support](https://github.com/AvaloniaUI/Avalonia/issues/22696) needs a separate check.

   **If no window opens**, launch the Master from a terminal in your graphical session. An X display connection failure prints guidance and exits with code 3. Check `printenv DISPLAY` and run `xwininfo -root` in the same terminal to verify that the display is accessible. A working Wayland socket alone is insufficient. For an unattended worker, use `agentgrid-node` instead. Resolve display access before testing Orca.
2. Start Orca and use **Tab** in a GTK application. Check that Orca announces control names and roles. If you hear only key names, resolve that baseline before testing the Master.
3. From the repository root in the same desktop session, launch an empty preview with a virtual audio driver. This keeps the test separate from your saved projects and microphone.

   ```sh
   profile=$(mktemp -d) && AGENTGRID_HOME="$profile" SDL_AUDIO_DRIVER=dummy \
     AGENTGRID_WHISPER_MODEL="$profile/missing.bin" \
     dotnet run --project src/AgentGrid.App -- --isolated-frontend
   ```

   The missing model forces the setup path even if your real account has Whisper installed. For a separate recording check, repeat the command with a working `whisper-cli` on PATH and the absolute path to a local model in `AGENTGRID_WHISPER_MODEL`. Keep `SDL_AUDIO_DRIVER=dummy` for both runs. The temporary profile alone does not prevent use of your default microphone.

4. Confirm Orca announces the Master on first activation. Select **Grid** in the details sidebar if another tab is active. F6 moves from the prompt to the selected details tab. Follow the sequence below with default shortcuts and the virtual audio driver. Use only a disposable draft. Do not send it.

   | Action | Expected feedback |
   | --- | --- |
   | Press **Ctrl+Alt+C** and type a short phrase | Orca identifies the **Task** input. |
   | Press **Shift+Tab** before starting dictation | Focus moves to **Dictate**. Check the accessible description for local transcription, the shortcut and how to discard. Record separately whether Orca speaks the explanation. No capture should begin on focus. |
   | Press **Tab** | Focus returns to **Task** with the draft unchanged. |
   | Press **Ctrl+Shift+D** once | While starting, expect **Checking local dictation** without a Stop button. With working Whisper, check for **Recording** and the Stop and Discard controls. With the missing model, expect setup help and no Stop button. Press **F1** to focus the setup link and check its description. Press **Esc** to dismiss, **Ctrl+Alt+C** to refocus Task, then **Ctrl+Shift+D** to reopen setup. |
   | Press **F6**, then **Esc** | Check that **Task** still has focus before F6. Orca should identify **Grid** on F6 while the notice remains visible. Escape closes the notice and leaves focus on **Grid**. |
   | Press **Shift+F6** | Orca identifies Task again. The phrase remains unchanged. |
   | Press **Ctrl+Alt+D** to focus Grid. In builds with [single-press dictation](dictation.md), press **Ctrl+Shift+D** again. | The recording indicator or setup help appears without moving keyboard focus. Press the shortcut again to stop virtual capture, or **Esc** to dismiss setup. A silent virtual input can report that no sound was detected. |

5. Switch away and back, then repeat. Also test starting Orca after the Master opens. Check that both startup orders announce controls without first needing to switch windows.
6. If focus moves silently, inspect AgentGrid in an AT-SPI inspector. The application should have the accessible desktop as its parent. A missing parent or an Orca warning containing `with parent None is not in the accessible desktop` matches the known failure. A correct parent still requires checking actual announcements.
7. Record the control names and roles announced, any missing feedback and the backend in [#224](https://github.com/ChrisPulman/AgentGrid/issues/224). Remove personal information from any excerpts. Avoid sharing raw screen reader logs, which may include text from other applications.

## Environment themes

Select a workspace before opening preferences, or open a task to configure its orchestrator computer. **Inherit** uses the next applicable theme. **System** follows the OS even when a different desktop default is set. The active task's orchestrator takes precedence over the workspace, then the General theme applies. Preferences are local to this Master profile.

If the keyboard and accessibility section of an otherwise readable settings file is invalid, the Master uses defaults and shows a recovery notice in General. Review the defaults and save to replace the invalid section.
