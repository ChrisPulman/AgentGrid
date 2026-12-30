# Reference project files in a prompt

Use a reference when the agent needs the current contents of a file on one of your project hosts. For example, you can ask “Why does this retry twice?” and include only the retry loop.

## Choose the source

1. Open a Git project and select its host in the **Project** panel. The host needs Git and a version of AgentGrid that supports references. Read-only access is sufficient.
2. In the prompt, select **Reference project file** (the angle brackets beside **Attach**) or press **Ctrl+Shift+F**. On macOS you can also use **⌘+Shift+F**. Check the host and folder at the top of the window.
3. Enter part of the relative path and press **Enter**. Search is case-insensitive and lists up to 200 matches. Narrow the search if your file is missing. Press **Down** in the search box to reach the first match, use the arrow keys to select a file and press **Enter** to open it.
4. Keep **Whole file** selected or clear it with **Space** and enter the first and last line numbers. Both endpoints are included, starting at 1. For a single line, enter its number twice.
5. Read the exact text in the preview, including the file label. Choose **Add reference** or press **Ctrl+Enter** (**⌘+Enter** on macOS). **Esc** cancels. Expand the file label in the prompt to check it again, or use **×** to remove it.
6. Add your instructions and press **Enter** to start, steer or queue according to your [task settings](task-controls.md). You can add more than one reference. Press **Ctrl+Shift+D** to [start dictating](dictation.md) and press it again to stop.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/reference-picker-dark.png">
  <img src="images/reference-picker-light.png" alt="Project reference picker showing the preview for line 2 of src/service.cs on the selected Linux host">
</picture>

## What leaves the host

The Master reads the source file to display the preview. Only the reviewed block goes into the prompt alongside your instructions. For example, selecting lines 2 through 3 of `src/retry.cs` could add this block.

```text
[Source: src/retry.cs#L2-L3]
if (attempt == limit)
    return;
[End of source]
```

Check for secrets before submitting. The excerpt becomes part of task history. Cloud agents receive the same prompt text even when they cannot open a local file path. A reference grants no access to the rest of the file. If a cloud agent cannot receive a separate attachment, remove that attachment or choose a computer-based agent.

## Changes and recovery

- **The file changed.** AgentGrid checks the file again when you confirm and before submitting the draft. Review the new preview or remove the stale reference and choose the lines again. If you changed projects or hosts, return to the original folder or replace the reference.
- **The task is queued.** The queue keeps a copy of the reviewed block. Running it later or steering it now uses those lines even if the file has changed. To use newer code, edit the queued prompt, remove its old source block and select the new lines.
- **No matches.** Check the selected host, its connection and Git installation. Search includes tracked and untracked working files. Git-ignored files, repository metadata and symbolic links are excluded. Use the path shown in the list, including its original case on case-sensitive systems.
- **The preview cannot open.** Use a UTF-8 text file up to 256 KiB. Both Windows CRLF and Unix LF line endings work. Reduce the selection if the combined prompt with references exceeds 512 KiB. For binary files, use **Attach** with an agent that accepts files.
