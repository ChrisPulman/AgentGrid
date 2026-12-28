# CLI projects and environments

The task CLI can save named project targets and references to owner credential files. Commands print one JSON response. Profile commands run locally and require no connected node.

```text
agentgrid-node task environment set --name office --config C:/private/office-owner.json
agentgrid-node task environment select --name office
agentgrid-node task environment list
agentgrid-node task environment show --name office

agentgrid-node task project set --name app --directory /work/app --installation codex --model example-model --environment office
agentgrid-node task project select --name app
agentgrid-node task project list
agentgrid-node task project show --name app
```

`set` adds or replaces a profile with the same name. Names accept 1–80 ASCII letters, digits, dashes and underscores and are case-sensitive. A project directory belongs to the authenticated host. Register its environment first when supplying `--environment`. Environment `--config` must refer to an existing absolute local owner credential file. The CLI reads that file only when connecting. Its content is never copied into the profile journal or emitted by profile commands.

On submission, `--project app` fills omitted directory, installation, model and environment values from that project. A selected project supplies the same defaults when no project is named. Explicit field values take priority. Supplying both an explicit directory and installation without `--project` bypasses the selected project's defaults. An explicit environment takes priority over the project's environment. Otherwise the selected environment supplies the credential path, falling back to `AGENTGRID_TASK_CONFIG` when no environment is selected.

```text
agentgrid-node task project remove --name app
agentgrid-node task environment remove --name office
```

Removing a selected profile clears that selection. An environment referenced by a project cannot be removed until those projects are updated or removed. Removing an environment preserves its external owner credential file.

Profiles are stored atomically in `AgentGrid/TaskCli/profiles.json` under the local application data directory. `AGENTGRID_TASK_PROFILES` can select a different local profile directory. The profile journal is limited to one MiB and rejects redirected storage paths. Concurrent edits use a file lock. A busy or inaccessible journal returns a transport error and can be retried. Malformed journals fail closed. Project defaults and named environments do not grant additional host permissions or bypass desktop approvals.
