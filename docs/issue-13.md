# Task lifecycle hooks

The host publishes version 1 start, approval request, completion and failure events to an owner-selected local outbox. Cancellation is a failure event. Subtask approval requests retain their lane and question identifiers. Prompts, paths, answers, tool arguments, exception messages, tokens and environment variables are excluded.

Stop the host and create `lifecycle-hooks.json` beside its private `node.json` using an account that owns the host folder.

```json
{
  "enabled": true,
  "handler": "journal",
  "recipient": "my-integration",
  "timeoutMilliseconds": 1000
}
```

Restart the host. The built-in journal handler writes `lifecycle-my-integration.log` in that same private folder. Recipient names contain 1 to 64 ASCII letters, digits or hyphens. Timeouts range from 1 to 30000 milliseconds. Missing, disabled, invalid and unknown handler configurations disable delivery. The default recipient is `events`.

The host reads this file only at startup. Project files, provider hooks, peer messages and remote settings cannot configure lifecycle hooks. No shell, executable, callback or repository command is launched. The journal handler has only the existing host account permissions and never grants approvals or changes host policy.

## Trusted custom handlers

Review and copy [the runnable C# consumer](https://github.com/ChrisPulman/AgentGrid/blob/main/docs/examples/lifecycle-consumer.cs) into a private owner-controlled folder. Customize its `Handle` function for the trusted integration. Launch it explicitly with .NET 11.

```powershell
dotnet run ./lifecycle-consumer.cs -- C:/private-host/lifecycle-my-integration.log
```

The example handles the current outbox once and prints the redacted task identifier and kind. Use your own scheduler to run a reviewed consumer. The host never starts it. Run consumers as a separate restricted account with read access to only the outbox when integrating third party code. Keep host tokens and configuration inaccessible to that account. A consumer gets event data only, with no capability to approve work or widen permissions.

Each line is `v1|task-guid|kind|lane|occurrence`. The complete line is its idempotency key. Start and terminal events use zero occurrence. Approval requests use the question identifier. Host delivery is serialized. Successfully appended keys survive host restarts and repeated retries are skipped. Integration handlers must also persist their handled keys before replaying side effects. Different hosts keep independent journals, so shared consumers must deduplicate across hosts.

## Audit and recovery

The outbox is the durable history of successful deliveries. The sibling `lifecycle-my-integration.audit.log` records each delivery outcome, including failures and timeouts. If the audit file also becomes unwritable, the in-process snapshot records that failure. The in-process `LifecycleHooks.Audit` snapshot retains the latest 100 delivery outcomes for diagnostics, including failed and timed out attempts. Hook failures do not fail tasks or answer approvals. Delivery timeouts cancel the append operation. Failed attempts are not marked delivered and explicit replay with the same event key can recover them. Automatic task event replay after a crash is not provided. A crash during an append can leave an incomplete line which consumers must ignore.

If a recipient becomes unwritable, stop the host, repair folder permissions or free disk space and restart. To replay failed deliveries directly through the reviewed consumer, run it with the audit file and `--audit`. This processes only failed or timed out entries. Persist handled event keys in custom integrations because a timed out write may have completed before cancellation. Preserve the outbox to preserve deduplication history. Archive only while the host and consumer are stopped. Removing a journal resets that recipient's deduplication history. Configuration changes take effect after restart. Disable by setting `enabled` to false and restarting.

## Platforms

Windows uses normal owner ACLs on the private host folder. Linux and macOS use owner-only directory permissions and a restrictive umask. Keep the outbox on local storage for predictable cancellation and append behavior. The C# consumer and event format are portable across all three systems. Use the platform's absolute path syntax in the consumer argument. There are no interface changes.
