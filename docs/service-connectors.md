# Service connectors

Open **Settings → Scheduled tasks → Connectors** on the Master. Each service starts disconnected. Select one service, enter the target and allowed sender, then paste a credential for that session. **Connect and read** makes an outbound request to that provider. **Refresh** checks for messages on demand. No public listener, webhook, background polling or inbound firewall rule is required.

See [service account setup and limits](service-adapters.md) for each provider's identifiers, permissions and message windows.

## Review and reply

1. Select a message. Treat its contents as untrusted, even from an allowed sender. Choose a project and a local agent on a computer with that checkout.
2. Choose **Review task**. Check the exact prompt and computer before approving. The Master starts an independent read-only review, without delegated workers, attachments, earlier conversation or shared memory. Provider use may cost credits. The source text becomes part of normal task history.
3. Further messages on the same thread link to the existing task. They do not automatically steer it. **Open task** shows its conversation. Use **Draft progress** or write a reviewed result. No provider output is posted automatically.
4. Choose **Review reply**, verify the target and content, then **Send once**. Replies may be visible to everyone who can access the destination. Keep credentials, private data and unwanted mentions out of the reply.
5. **Disconnect** clears the selected session, including its credential and pending approval. Closing the window disconnects all services. Already submitted work continues. Disconnect cannot recall a request that reached a provider or revoke a provider token. Revoke credentials at the service when necessary.

The Master's private `channel-links` directory stores task IDs and hashed scope and delivery identifiers. Connection credentials and message bodies are excluded. Repeated events collapse within a fetch. The same source, target, allowed sender and thread can reserve one task across restarts. An exact reply can be attempted only once per thread. If submission or delivery is uncertain, inspect the task list or destination before taking further action. The Master retains the claim to avoid duplicate external effects.
