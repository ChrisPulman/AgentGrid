# Machine provider commands

The **Task machines** window accepts an owner-installed executable that provisions disposable Linux or macOS machines. Install and configure that executable under your account before selecting it. AgentGrid invokes the absolute file directly with one argument, sends one UTF-8 JSON object to stdin and closes stdin. The operation argument is `quote`, `provision`, `recover` or `release`.

The executable receives infrastructure metadata. The task prompt, selected agent and AgentGrid pairing credentials are delivered separately over the authenticated node connection. Provider credentials should use the owner's existing credential store. Keep credentials out of executable arguments, repository URLs, JSON replies and logs.

## Requests

Every operation carries the same Master-issued transaction identifier. Treat this identifier as the resource ownership and idempotency key.

```json
{
  "version": 1,
  "id": "57b175ab-97cb-4794-a032-1ba4b87c6703",
  "spec": {
    "image": "team-agent-image",
    "size": "small",
    "region": "region-a",
    "minutes": 30,
    "budgetUsd": 4.00,
    "repository": "https://github.com/example/project",
    "revision": "main"
  },
  "costUsd": 1.25,
  "validUntil": "2026-12-28T14:05:00+00:00",
  "deadline": "2026-12-28T14:30:00+00:00"
}
```

Quote requests use zero cost and default timestamps. A provision request contains the cost and quote validity the owner reviewed, plus the exact expiry time for the resource. Recovery and release requests can arrive after quote expiry and use default `deadline`. They must locate all resources through `id`, including when provisioning failed before returning a response.

Input and each output stream are limited to 65,536 UTF-16 characters after decoding UTF-8. The process must exit after its response. AgentGrid caps each command at five minutes and also observes the caller's shorter deadline. Cancellation stops the owned process tree. A killed provisioning process does not itself prove that the cloud resource was released, which is why the provider must support cleanup by transaction ID.

## Replies

All replies must contain `version: 1` and the exact `id`. Exit zero only after writing one complete JSON object. Write owner diagnostics to stderr. AgentGrid reports a generic command error and does not copy those diagnostics into task history.

For `quote`, return the maximum total charge in USD for the complete approved lifetime. Include compute, attached storage, network, setup and cleanup costs that the provider can charge. The quote must remain within `budgetUsd`. Its expiry must be in the future and no more than fifteen minutes away.

```json
{
  "version": 1,
  "id": "57b175ab-97cb-4794-a032-1ba4b87c6703",
  "costUsd": 1.25,
  "validUntil": "2026-12-28T14:05:00+00:00",
  "summary": "One team-agent-image machine for 30 minutes, including storage and cleanup",
  "budgetEnforced": true,
  "lifetimeEnforced": true
}
```

`quote` must avoid allocating billable resources. Return the two enforcement flags only when the adapter implements both guarantees on the provider side. It needs to cap the complete charge and release resources at expiry even if the Master, network or provider command disappears. The Master rejects adapters that cannot confirm those guarantees.

For `provision`, return the approved cost, the exact requested deadline, both enforcement flags, a literal OpenSSH alias and an absolute POSIX checkout path.

```json
{
  "version": 1,
  "id": "57b175ab-97cb-4794-a032-1ba4b87c6703",
  "costUsd": 1.25,
  "deadline": "2026-12-28T14:30:00+00:00",
  "budgetEnforced": true,
  "lifetimeEnforced": true,
  "alias": "agentgrid-job-57b175ab",
  "checkout": "/home/agent/task"
}
```

Before returning, create an isolated machine, arrange the provider-side expiry, prepare the requested checkout and make a compatible `agentgrid-node` and selected agent available in the remote noninteractive environment. Configure the SSH alias and verified known-host entry for this new resource using the provider's trusted host identity. The alias must contain only ASCII letters, digits, periods, underscores and hyphens and must not start with a hyphen. It must address this transaction's isolated host. AgentGrid requires the host key and verifies the checkout over the authenticated route before starting work.

For `recover`, snapshot work before releasing the machine and return `recovery` as the absolute path of a durable artifact on the Master's computer. Preserve commits and relevant working files. An existing recovery artifact must be returned again on retries. If no work or resource ever existed, return an empty string. The path must exist when returned.

```json
{
  "version": 1,
  "id": "57b175ab-97cb-4794-a032-1ba4b87c6703",
  "recovery": "/home/owner/agentgrid-recovery/57b175ab.bundle"
}
```

For `release`, return `released: true` only when all transaction-owned resources have been removed. Repeating release after successful cleanup must return the same success.

```json
{
  "version": 1,
  "id": "57b175ab-97cb-4794-a032-1ba4b87c6703",
  "released": true
}
```

## Adapter responsibilities

Persist the transaction manifest before the first provider-side change and tag every owned machine, disk, address, firewall rule and job with the transaction ID. After an interrupted operation, inspect that manifest and the provider's state before continuing. Reusing the transaction must never create a second machine or repeat a billable setup step.

Recovery and release must work after partial startup, cancellation, timeout and process failure. They must remove only resources owned by this transaction. Save recovered work before removal, keep an independently reachable recovery record and report any incomplete deletion. Server-side expiry still has to enforce the cost and lifetime approval when recovery is unavailable.

The protocol does not include a built-in Azure, AWS or Google adapter. An owner-provided command is trusted code running with that owner's cloud credentials. The enforcement flags are adapter commitments that AgentGrid validates at the protocol boundary. Verify the adapter against its provider's current APIs and billing behavior before using it for paid work.

## Local transport verification

`tools/AgentGrid.MachineFixture` is a C# protocol fixture that allocates no cloud resources. Build it separately from the solution, set `AGENTGRID_MACHINE_FIXTURE` to the compiled executable and run the explicit TUnit test `/*/*/MachineProviderTests/ExecutableFixture`. The test verifies the real process exchange, durable local recovery, repeated release, bounded output and cancellation of a hung child.
