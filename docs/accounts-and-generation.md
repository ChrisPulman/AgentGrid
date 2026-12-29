# Accounts and drafting in the Master

## Choose an account for one turn

Open **Accounts** above the prompt. The current conversation owner stays visible while you choose an installed orchestrator on a paired host. Each account needs its own signed-in agent installation or home. Set up sign-in on that host. The Master orchestrates the installation and never copies a login between homes.

1. Choose the host and agent, then pick a model and reasoning effort advertised by that installation. The default follows the provider.
2. Choose **Save preset** to remember a name and these choices in the Master profile. Saving alone leaves routing unchanged.
3. Choose **Use for next turn**. Check the preset above the prompt. **Clear next selection** restores normal routing. Removing a preset leaves the installation and existing work intact.

An explicit choice applies to one accepted manual send in the reviewed workspace and conversation. There is no automatic fallback to a different account for that send. Active steering, queued work and schedules keep their own routes. A new installation receives conversation text for context and starts a new provider session. Review the conversation before switching accounts. Worker selection is independent.

If the host goes offline, the model disappears or the workspace changes, reopen Accounts. Check the project folder and quota, sign in again on the host if needed, then refresh the provider. A provider can also reject an expired login after submission. Review its error before retrying.

## Review a suggestion

**Suggest a task title** immediately asks that task's existing orchestrator for a title. Edit the suggestion, then choose **Use title**, or choose **Leave unchanged**. Closing the window or pressing Escape cancels the pending request and discards late responses. There is no provider setup or second send step.

Only the task's prompt (limited to 12,000 characters, with recognizable credentials redacted) is included. It uses the task's existing host, installation, model and effort in a separate read-only request; worker lanes, tool output, reasoning, shared memory and conversation sessions are excluded. The provider may charge for this request. The task's routing, permissions and saved drafting defaults remain unchanged. If the orchestrator is unavailable or returns no title, the original title remains. Reconnect it and invoke the action again to retry. If the task changes or another orchestrator takes over, AgentGrid discards pending suggestions. Updated hosts report the replacement installation, model and effort separately from the old conversation session. When an older host cannot identify the replacement, leave the title unchanged or rename the task manually.

The following drafting tools retain their provider review workflow:

| Action | Effect of **Use draft** |
| --- | --- |
| Suggest branch | Fills the branch field for review before creating a worktree |
| Draft with model | Updates the publication preview after generating details. Use a Conventional Commit title on line one and a body underneath |
| Clean up text | Places an edited copy in the composer without sending or rewriting the conversation |

Offline suggestions use local text rules. To use a model, turn off offline suggestions, enter the complete OpenAI-compatible chat completions URL and choose a model identifier. An example local URL is `http://127.0.0.1:8080/v1/chat/completions`. Remote URLs require HTTPS. Omit credentials, query strings and fragments. If authentication is required, set an environment variable such as `AGENTGRID_GENERATION_TOKEN` before starting the Master and enter only its name. **Save provider defaults** remembers the endpoint, model and variable name separately for each action. Save in offline mode to clear that action's destination.

Review the source carefully. Suggested input is limited to 12,000 characters. Transcript extraction uses user and assistant text. Automatic redaction can miss sensitive content. Select **Review external request**, inspect the destination and JSON, then choose **Send request** only if you trust the provider with that text and the selected credential. The provider may charge you. Editing the source or settings invalidates the preview. Each retry needs a fresh review.

The model must return a non-streaming chat completion within one minute and one MiB. Redirects are disabled. For an authentication error, update the environment variable and restart the Master. For a missing model, check the URL and model identifier or use offline suggestions. Cancelling discards pending results and cannot recall data already sent.
