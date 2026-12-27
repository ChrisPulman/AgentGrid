# Review diff comments and request revisions

Pair a trusted host through the existing connection flow and verify its fingerprint before approving the connection. Use a host account and task permissions appropriate to the repository. This feature needs no extra service or package.

Open a project on a trusted connected host and select the task whose work you are reviewing. Open a changed file in the Project tab. The diff shows row numbers starting at one, including hunk headings and removed rows. These are displayed diff rows rather than source line numbers.

Tab to First diff row and Last diff row, enter an inclusive range, then Tab to Review feedback. Write the requested change and activate Add comment with the keyboard. Each note keeps the host, folder, file, full diff revision fingerprint, range and quoted lines. Comments stay in this application session and are lost when it closes.

Select Include in request for the unresolved comments to send. Activate Review request and inspect the exact preview and task identity. Confirm revision request sends that preview to the selected task. Cancel request keeps all notes without sending. Existing composer text, files and source references stay untouched. An active task receives steering and a completed task receives a continuation. Existing host permissions still apply. No commit is requested.

![Review comments in the light theme](images/issue-5-review-Light.png)

![Review comments in the dark theme](images/issue-5-review-Dark.png)

Refresh the Project tab after the task changes files. Notes are marked outdated until their file is compared again. A changed diff fingerprint keeps its notes outdated. Inspect the new numbered rows and add a new note rather than assuming that an old line still identifies the same code. Resolve a note with the Resolved checkbox and uncheck it to reopen. Outdated selected notes cannot be prepared for sending.

If the task or project changes during confirmation, prepare the request again. If the host disconnects or rejects the message, the notes remain available. Reconnect and prepare a new preview before retrying. After a transport timeout, inspect the task transcript before retrying to avoid a duplicate request. Empty feedback and invalid ranges do not create comments.

The same Avalonia controls and Tab, Shift+Tab, Space and Enter keyboard paths apply on Windows, Linux and macOS. Theme resources follow the application's light or dark choice. Host paths retain their own platform format and are never opened as local paths. Headless keyboard, accessible name and theme checks run in the test suite. Native Linux and macOS screen reader verification requires those platforms and was not performed in the Windows development environment.
