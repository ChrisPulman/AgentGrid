<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="branding/hero-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="branding/hero-light.png">
    <img src="branding/hero-light.png" alt="AgentGrid — One grid. Every agent." width="640">
  </picture>
</p>

**[Download AgentGrid](https://github.com/ChrisPulman/AgentGrid/releases/latest)** · [Installation guide](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started) · [User wiki](https://github.com/ChrisPulman/AgentGrid/wiki) · [Troubleshooting](https://github.com/ChrisPulman/AgentGrid/wiki/Troubleshooting)

**AgentGrid brings Claude Code, OpenAI Codex, GitHub Copilot and other coding agents into one desktop workspace.** Start with one agent on your computer. When you have more work to share, let one agent lead and others help, even across different computers.

Ask for a health check, tests and a README update in one prompt. In this sample project, Claude Code splits the work across two computers. Codex asks before running the tests on the build server. You can inspect the command and decide whether to allow it.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/guide-task-dark.png">
  <img src="docs/images/guide-task.png" alt="Claude Code coordinating three workers while Codex requests permission to run the health check tests on the build server" width="100%">
</picture>

*View the sample task at full size in [light mode](docs/images/guide-task.png) or [dark mode](docs/images/guide-task-dark.png).*

## What's new in [AgentGrid 0.6.0](https://github.com/ChrisPulman/AgentGrid/releases/tag/v0.6.0)

Dictate a prompt, pause a team across computers and pick up the conversation after a restart. Review changes line by line, branch a conversation to try another approach or restore selected files from a checkpoint. [Read the release notes and download 0.6.0](https://github.com/ChrisPulman/AgentGrid/releases/tag/v0.6.0).

> **Upgrading from 0.5.0?** Update the Master first, then bring every participating node to 0.6.0 before starting new work. This release uses protocol 4. [Follow the upgrade guide](https://github.com/ChrisPulman/AgentGrid/wiki/Updates).

## Get started

You need one computer and a [supported coding agent](https://github.com/ChrisPulman/AgentGrid/wiki/Agents). Use your existing agent account. The native downloads run without the .NET SDK.

1. **[Download the latest release](https://github.com/ChrisPulman/AgentGrid/releases/latest)** for [Windows](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started#windows) or [Linux](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started#linux) on x64 or ARM64, or [macOS on Apple silicon](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started#macos).
2. **Open AgentGrid** and go to **Settings → This computer**. Enable your agent or choose **Install agents…**. Sign in to the agent in a terminal as the same user who runs AgentGrid.
3. **Choose a leader.** In **Settings → Nodes**, set the agent’s access to `ReadOnly` for this walkthrough. In **Settings → Orchestrators**, add that agent as the first entry.
4. **Open a project folder**, paste the prompt below and press **Enter** or choose **Start**. Use **Shift+Enter** for a new line.

> Where does this project start? Trace one request or user action through the code. Show me the files I should read first and explain how they fit together. Leave the files unchanged.

Open the files the agent cites and compare them with its explanation. For a first edit, switch to [Supervised access](https://github.com/ChrisPulman/AgentGrid/wiki/Settings#access) if your agent supports it and the computer allows it. Ask for a small change, then inspect the diff in **Project**.

Control approved projects from Microsoft Teams with the [Teams setup guide](docs/teams.md).

## From prompt to code review

- **Give the agent context.** Press **Ctrl+Shift+D** to [dictate](https://github.com/ChrisPulman/AgentGrid/wiki/Tasks#dictate) or **Ctrl+Shift+F** to [include specific lines from a project file](https://github.com/ChrisPulman/AgentGrid/wiki/Project-references). You can also send a selection from [VS Code or JetBrains](https://github.com/ChrisPulman/AgentGrid/wiki/Editor-integrations).
- **Direct work as it happens.** [Steer](https://github.com/ChrisPulman/AgentGrid/wiki/Tasks#choose-what-enter-does) changes the current task. **Queue** saves a follow-up for later. Choose which action **Enter** takes in **Settings → General → Prompt**. [Pause and resume](https://github.com/ChrisPulman/AgentGrid/wiki/Tasks#pause-and-resume) across nodes, even after a restart.
- **Review the result.** Open **Project**, choose a changed file and [comment on specific diff rows](https://github.com/ChrisPulman/AgentGrid/wiki/Diff-review). In the health check example, you can ask for a test that verifies the build number before committing.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/guide-project-dark.png">
  <img src="docs/images/guide-project.png" alt="Project view showing the new /health endpoint in app.py and a review comment requesting a test for the build number" width="100%">
</picture>

*Review the change at full size in [light mode](docs/images/guide-project.png) or [dark mode](docs/images/guide-project-dark.png).*

To continue an existing Claude Code or Codex session, [preview its transcript](docs/issue-42.md) in **Settings → Imported sessions**. Select the original project and account before resuming. The Master retains a copy only if you opt in.

To change accounts or models after a turn, choose [**Switch provider**](docs/issue-7.md#switch-provider-in-place). The form shows whether the provider can resume directly or needs a reviewed copy of the conversation. You can add a summary and a text file before sending.

To try the same prompt with several agents, open a finished Git project task and choose [**Compare agents**](docs/candidate-comparison.md). Review the independent worktrees side by side, then stage one candidate while keeping the alternatives.

Open [Change requests](docs/change-requests.md) on the selected node to review GitHub pull requests or GitLab merge requests, navigate stacked branches, draft fixes for failed checks and publish reviewed commits.

Use [Git review](docs/git-review.md) for a commit graph, revision and turn comparisons, image and HTML review, partial staging and guarded force-with-lease pushes. Enable [change attribution](docs/git-review.md#identify-contributors) to trace worker merges and editor saves by task and contributor.

Coordinate local repositories and plain folders with [Project groups](docs/project-groups.md). Align task branches, attach references across roots and recover files one repository at a time.

Use [Task worktrees](docs/task-worktrees.md) to create or import a linked Git checkout, review setup scripts and reopen an archived branch.

Use [Workspace panes](docs/workspace-panes.md) to browse files, review replacements, format code and inspect Git blame. Preview documents, diagrams, images and media or edit CSV and TSV cells beside the conversation. [Review Jupyter notebooks](docs/notebooks.md) and run approved cells on a selected node.

Use **Browser → Open workspace browser** to [inspect pages with a dedicated browser profile](docs/workspace-browser.md), switch viewport sizes or view console and network events.

Open [Workspace services](docs/workspace-services.md) to list approved development servers on a project node, forward one to a free local port and open its preview. Run `agentgrid-node service status` on the Master to check active mappings.

[Automation](docs/automation-routes.md) starts tasks on recurring schedules or signed GitHub events, with checkout prechecks, optional session reuse and a delivery history.

[Remote nodes](docs/remote-nodes.md) connects the Master to WSL distributions and SSH profiles, with isolated setup and automatic reconnection.

[Trusted devices](docs/trusted-devices.md) explains how to pair a desktop or CLI with several nodes, browse projects, reconnect to running tasks, configure an SSH fallback and revoke one registration.

[Mobile companions](docs/mobile.md) covers private Android and iOS pairing, task review, offline follow-ups and optional notifications.

[Guest review](docs/guest-review.md) explains how to share one conversation snapshot and moderate messages and attachments before sending them to an agent.

[Task machines](docs/task-machines.md) runs one supervised task on a temporary machine through a configured cloud provider. Review its total price and lifetime before launch, then track recovery and release.

[Assistant access](docs/assistant-access.md) lets an external MCP client discover one project, follow a shared task or start and message read-only tasks with explicit permission.

[Workflows](docs/workflows.md) runs named steps with delays, signals, approvals and cleanup. Reopen the Master to resume from a saved checkpoint and inspect child task output.

[Project planning](docs/project-planning.md) brings GitHub Projects, Linear and Jira issues into the Master with local drafts, worktree links and reviewed task launches.

[Project terminals](docs/project-terminals.md) let a trusted Master open an interactive shell in a project folder after the node owner grants access.

Type `/` to choose a provider command or use **Drafts** to save a prompt for later. [Drafts and replies](docs/draft-workflow.md) covers prompt links, command support and reviewed file attachments.

Select a task card and expand [**Native subagents**](docs/native-subagents.md) to inspect the children reported by Claude Code or Codex. Available controls depend on the active provider turn.

Open the [**Activity inbox**](docs/activity-inbox.md) to review tasks across workspaces. Filter by computer, project, agent or attention state. Pending approvals stay visible even when the task is snoozed or archived.

Want to try a different solution? [Branch the conversation](https://github.com/ChrisPulman/AgentGrid/wiki/Branching) into an independent task. Choose a separate Git worktree to isolate the edits. To revisit an earlier turn, [preview a checkpoint](https://github.com/ChrisPulman/AgentGrid/wiki/Task-checkpoints) before restoring files or recovering conversation context.

## Explore the grid

The [AgentGrid wiki](https://github.com/ChrisPulman/AgentGrid/wiki) has step-by-step instructions, screenshots and connection diagrams.

| I want to… | Open the guide |
| --- | --- |
| Choose a model, set limits or add a second account | [Settings](https://github.com/ChrisPulman/AgentGrid/wiki/Settings) · [Agents](https://github.com/ChrisPulman/AgentGrid/wiki/Agents) · [Usage and capacity](https://github.com/ChrisPulman/AgentGrid/wiki/Capacity) |
| Attach files, choose skills or revisit task history | [Tasks and prompts](https://github.com/ChrisPulman/AgentGrid/wiki/Tasks) · [Skills and MCP bundles](https://github.com/ChrisPulman/AgentGrid/wiki/Bundles) |
| Track estimated costs and control what agents can do | [Usage and budgets](https://github.com/ChrisPulman/AgentGrid/wiki/Task-budgets) · [Project policies](https://github.com/ChrisPulman/AgentGrid/wiki/Project-policies) |
| Share task memory with automatic setup on the selected orchestrator (protocol 5) | [Shared task memory](docs/reactive-memory.md) |
| Annotate a local web page or open a pull request | [Review design context](docs/design-context.md) · [Web preview](https://github.com/ChrisPulman/AgentGrid/wiki/Web-preview) · [Projects and Git](https://github.com/ChrisPulman/AgentGrid/wiki/Projects) |
| Check on a running task from my phone | [Browser control](https://github.com/ChrisPulman/AgentGrid/wiki/Browser-control) |
| Review service messages and send approved replies | [Service connectors](docs/service-connectors.md) |
| Run a fixed task on demand or on a schedule | [Bots and caller access](docs/bots.md) |
| Automate tasks and pull request reviews | [Task CLI and conversations](docs/issue-11.md) · [API](https://github.com/ChrisPulman/AgentGrid/wiki/Task-automation) · [GitHub Actions](https://github.com/ChrisPulman/AgentGrid/wiki/GitHub-Actions) · [Lifecycle hooks](https://github.com/ChrisPulman/AgentGrid/wiki/Lifecycle-hooks) |
| Share work over a local network, Tailscale or the cloud | [Connect computers](https://github.com/ChrisPulman/AgentGrid/wiki/Connecting-computers) · [Cloud agents](https://github.com/ChrisPulman/AgentGrid/wiki/Cloud-agents) |
| Run a recurring review while I’m away | [Goals and schedules](https://github.com/ChrisPulman/AgentGrid/wiki/Automation) · [Background services](https://github.com/ChrisPulman/AgentGrid/wiki/Services) |
| Manage a headless server or update the grid | [Node commands](https://github.com/ChrisPulman/AgentGrid/wiki/Node-commands) · [Storage](https://github.com/ChrisPulman/AgentGrid/wiki/Storage) · [Updates](https://github.com/ChrisPulman/AgentGrid/wiki/Updates) |

**Before pairing computers**, read the [security guide](https://github.com/ChrisPulman/AgentGrid/wiki/Security). AgentGrid encrypts connections with TLS and pins the host certificate during pairing. A paired desktop can start agents with the host user’s permissions. Only pair computers you trust with your project and attachments.

[Compare AgentGrid with Claude Code and Codex](https://github.com/ChrisPulman/AgentGrid/wiki/Comparison) · [Explore the roadmap](https://github.com/ChrisPulman/AgentGrid/wiki/Roadmap) · [Report an issue](https://github.com/ChrisPulman/AgentGrid/issues/new)

## Build

[![Build and test](https://github.com/ChrisPulman/AgentGrid/actions/workflows/ci.yml/badge.svg)](https://github.com/ChrisPulman/AgentGrid/actions/workflows/ci.yml)

AgentGrid is written in C# on .NET 11. The Avalonia desktop app and headless node share the same engine.

<details>
<summary>Build from source, run tests and publish native programs</summary>

Install the SDK selected by [global.json](global.json) (**.NET 11.0.100**, with `latestFeature` roll-forward), then run from the repository root:

```text
dotnet restore AgentGrid.slnx
dotnet build AgentGrid.slnx -c Release
dotnet test --project tests/AgentGrid.Tests -c Release --no-build
dotnet run --project src/AgentGrid.App
```

The tests use **TUnit** with **Microsoft.Testing.Platform**. Repository automation and agents should run or inspect them through **Mtpunittestmcp**, and use TUnit assertions for new tests.

To exercise the node from source, pass commands after `--`, for example:

```text
dotnet run --project src/AgentGrid.Node -- help
dotnet run --project src/AgentGrid.Node -- setup
dotnet run --project src/AgentGrid.Node -- run
```

### Publish native programs

Native AOT publishing requires the target platform's native build toolchain. Build on the target operating system; an optional runtime identifier selects the target architecture supported by that environment.

```text
dotnet run build/publish.cs
dotnet run build/publish.cs win-x64
```

The first command selects the current runtime. Output goes to `artifacts/<runtime>/` and contains both `AgentGrid` and `agentgrid-node`. CI publishes `win-x64`, `linux-x64` and `osx-arm64` on their matching systems. This is executable publishing; the solution is not currently distributed as NuGet packages.

See [Release](docs/release.md) for the signed installers and WinGet.

To run the message-processing benchmarks:

```text
dotnet run --project benchmarks/AgentGrid.Benchmarks -c Release
```

| Folder | Content |
| --- | --- |
| `src/AgentGrid.Core` | Messages between hosts, the client and the pairing. |
| `src/AgentGrid.Engine` | Agents, limits, projects and the orchestrator. |
| `src/AgentGrid.Node` | The node program and its services. |
| `src/AgentGrid.App` | The desktop program. |
| `tests/AgentGrid.Tests` | TUnit tests for the protocol, engine, desktop models and node. |
| `benchmarks/AgentGrid.Benchmarks` | BenchmarkDotNet measurements. |
| `build/publish.cs` | Native publishing for both programs. |
| `branding` | Hero, logo and application/package artwork. |

</details>

## License

[MIT](LICENSE)
