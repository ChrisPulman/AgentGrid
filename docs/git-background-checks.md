# Git in unattended processes

The Master and standalone Node set an inherited Windows error mode at startup so critical startup failures can be returned to the process. They do not change Windows settings for other applications.

Catalog checks start providers to read models and account usage. These short-lived processes have an empty Git transport allowlist. This prevents Git from starting HTTPS or SSH transfers for background repository updates while the provider is shutting down. Account APIs remain available. Regular tasks, project operations and plugin imports retain their configured transport policy.

AgentGrid disables interactive terminal and credential prompts for unattended Git commands. Configure repository access outside the background task. If authentication fails, check credentials and remote access before retrying. Windows startup errors are distinct from missing Git installations. A failed command without diagnostic text reports its exit code without exposing captured file contents.

Restart each installed Master or standalone Node after upgrading to pick up these changes. Already running processes keep their previous settings. Independent terminals, editors and desktop Git clients have their own error policies.
