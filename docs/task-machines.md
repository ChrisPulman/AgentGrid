# Task machines

Open **Settings → General → Connections → Remote nodes** and choose **Task machines**. Each approved lease runs one supervised task on its own host. The machine stays outside your permanent grid. Other computers never receive its connection credentials.

## Set up the provider

Choose an owner-installed executable implementing the [machine provider protocol](machine-provider.md). AgentGrid runs this program with your account permissions, including during cleanup after a restart. Only select a program you trust and control. Keep the executable at the same absolute path until every lease has been released.

The provider must enforce the approved lifetime and total price even when the Master goes offline. It must prepare an SSH alias with a verified host key, a compatible `agentgrid-node` on the remote shell's PATH and a clean checkout. The image needs a working local agent installation signed in on that machine. The provider handles private repository access. Keep credentials out of the URL and prompt.

## Run a task

1. Choose the image, size, region, lifetime in minutes and maximum total cost in USD. Specify the HTTPS origin URL, branch or full commit, installed agent name or identifier, and task prompt.
2. Request a quote. Check the amount, expiry and provider details against your configuration. Editing the request clears approval. The quote operation sends infrastructure and checkout settings to the provider. The prompt goes to the paired agent only after checkout verification.
3. Approve and launch. The Master records the lease before provisioning. It verifies the SSH host key, pairs a fresh node over a loopback forward and checks the native Git root, origin, revision and clean working tree. It refuses an unrelated checkout or hosted agent.
4. Follow the conversation and respond to approvals in the Master. Cancellation, timeout, failed setup and completion all trigger cleanup. Closing the machine window leaves an approved task running. Quitting the Master initiates cleanup.

## Recover work and verify release

The provider retrieves work as a local artifact. Review its contents before applying changes. AgentGrid does not automatically merge recovered work. An early failure can leave no files to recover.

Recovery and release have independent deadlines. The Master attempts release even when recovery fails. If cleanup needs attention, inspect the lease, check your provider account and retry cleanup. Retries reuse the original lease ID. They do not create a replacement machine. Keep the provider's snapshot until you have verified the local artifact.

After an interrupted Master session, reopening the same profile reconciles unfinished leases. If the journal is unreadable, check the cloud account directly. A local timer cannot confirm that a provider stopped billing. The provider is responsible for enforcing limits, preserving recoverable work and reporting actual resource release.
