<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="branding/hero-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="branding/hero-light.png">
    <img src="branding/hero-light.png" alt="AgentGrid — One grid. Every agent." width="640">
  </picture>
</p>

**[Download AgentGrid](https://github.com/ChrisPulman/AgentGrid/releases)** · [Installation guide](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started) · [User wiki](https://github.com/ChrisPulman/AgentGrid/wiki) · [Troubleshooting](https://github.com/ChrisPulman/AgentGrid/wiki/Troubleshooting)

**AgentGrid brings Claude Code, OpenAI Codex, GitHub Copilot and other coding agents into one desktop workspace.** Start with one agent on your computer. When you have more work to share, let one agent lead and others help, even across different computers.

## What's new in AgentGrid 0.7.0

- **Direct parallel tasks.** Reuse one orchestrator across projects, match worker IDs to assignments and steer a specific worker. [See the walkthrough](#run-two-tasks-with-one-orchestrator).
- **Share task memory.** The selected orchestrator sets up [ReactiveMemory](docs/reactive-memory.md) for the Master and participating providers. You choose when to share and whether cloud agents receive recalled context.
- **Arrange your workspace.** Pin or collapse either sidebar and drag its inside edge to resize it. Review the [inbox](docs/activity-inbox.md), run a [notebook](docs/notebooks.md), inspect a [browser tab](docs/workspace-browser.md) or control a [test device](docs/test-devices.md).
- **Test a mobile project.** In the prompt, open **More options → Test devices**. Choose a running Android emulator or iOS simulator for the task, or select **Auto**. [Approve temporary access](docs/test-devices.md#give-an-agent-temporary-access) for the orchestrator or worker on that host and review each action.
- **Work away from the desktop.** [Install the signed Android APK](docs/mobile-android.md), scan a one-use QR code, [switch between paired Masters](https://github.com/ChrisPulman/AgentGrid/wiki/Mobile) or connect approved projects to [Microsoft Teams](docs/teams.md).
- **Automate repeat work.** Connect [signed GitHub events and schedules](docs/automation-routes.md) to tasks or build [workflows](docs/workflows.md) with checkpoints, approvals and cleanup.

> **Upgrading from 0.6.0?** Version 0.7.0 uses protocol 5. Update the Master first, then each participating node before starting new work. Open **AgentGrid updates** beside Settings to check, download, install and restart. [Upgrade and recovery](https://github.com/ChrisPulman/AgentGrid/wiki/Updates) · [All feature guides](docs/README.md)

## Get started

You need one computer and a [supported coding agent](https://github.com/ChrisPulman/AgentGrid/wiki/Agents). Use your existing agent account. The native downloads run without the .NET SDK.

1. **[Download AgentGrid 0.7.0](https://github.com/ChrisPulman/AgentGrid/releases)** for [Windows](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started#windows) or [Linux](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started#linux) on x64 or ARM64, or [macOS on Apple silicon](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started#macos).
2. **Open AgentGrid** and go to **Settings → This computer**. Enable your agent or choose **Install agents…**. Sign in to the agent in a terminal as the same user who runs AgentGrid.
3. **Choose a leader.** In **Settings → Nodes**, set the agent’s access to `ReadOnly` for this walkthrough. In **Settings → Orchestrators**, add that agent as the first entry.
4. **Open a project folder**, paste the prompt below and press **Enter** or choose **Start**. Use **Shift+Enter** for a new line.

In **Settings → Nodes**, you can [choose a lower-cost alternative](docs/remote-nodes.md#choose-a-lower-cost-model-for-routine-work) for routine subtasks. The orchestrator keeps your normal model for other work.

To reserve a computer for other uses, set [weekly availability](docs/remote-nodes.md#set-weekly-availability) for its agents in **Settings → Nodes**. The orchestrator plans work around the remaining time.

> Where does this project start? Trace one request or user action through the code. Show me the files I should read first and explain how they fit together. Leave the files unchanged.

Open the files the agent cites and compare them with its explanation. For a first edit, switch to [Supervised access](https://github.com/ChrisPulman/AgentGrid/wiki/Settings#access) if your agent supports it and the computer allows it. Ask for a small change, then inspect the diff in **Project**.

For a first supervised task, ask for a health check endpoint, tests and a README entry. Review each command request before approving it.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/guide-task-dark.png">
  <img src="docs/images/guide-task.png" alt="A supervised health check with a pending request to run tests on the build server" width="100%">
</picture>

## From prompt to code review

- **Give the agent context.** Press **Ctrl+Shift+D** to [dictate](https://github.com/ChrisPulman/AgentGrid/wiki/Tasks#dictate) or **Ctrl+Shift+F** to [include specific lines from a project file](https://github.com/ChrisPulman/AgentGrid/wiki/Project-references). You can also send a selection from [VS Code or JetBrains](https://github.com/ChrisPulman/AgentGrid/wiki/Editor-integrations).
- **Direct work as it happens.** [Steer](https://github.com/ChrisPulman/AgentGrid/wiki/Tasks#choose-what-enter-does) changes the current task. **Queue** saves a follow-up for later. Choose which action **Enter** takes in **Settings → General → Prompt**. [Pause and resume](https://github.com/ChrisPulman/AgentGrid/wiki/Tasks#pause-and-resume) across nodes, even after a restart.
- **Review the result.** Open **Project**, choose a changed file and [comment on specific diff rows](https://github.com/ChrisPulman/AgentGrid/wiki/Diff-review). In the health check example, you can ask for a test that verifies the build number before committing.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/guide-project-dark.png">
  <img src="docs/images/guide-project.png" alt="Project view showing the new /health endpoint in app.py and a review comment requesting a test for the build number" width="100%">
</picture>

*Review the change at full size in [light mode](docs/images/guide-project.png) or [dark mode](docs/images/guide-project-dark.png).*

## Run two tasks with one orchestrator

Start the health check task. Choose **New task**, select the same project or another one and ask for a documentation review. Choose the same orchestrator if you like. Each task has its own selected nodes, access rules, approvals and conversation.

```mermaid
flowchart TD
    M["Master · choose nodes and review approvals"] --> A["Task A · add the endpoint"]
    M --> B["Task B · review the docs"]
    A --> O["Selected orchestrator"]
    B --> O
    O --> C{"Eligible host has capacity?"}
    C -->|Yes| W["Run assignment in a worker copy"]
    C -->|No| Q["Wait for capacity or cancel"]
    W --> R["Return changes for review in the original task"]
```

The orchestrator reserves capacity before copying files and considers each host’s limits. An assignment pinned to a busy node can wait. For overlapping edits, use [separate worktrees](docs/task-worktrees.md) and review conflicts before merging. See [parallel tasks](docs/task-controls.md#run-tasks-in-parallel) and [host capacity](https://github.com/ChrisPulman/AgentGrid/wiki/Capacity).

### Steer the right assignment

The orchestrator card appears first. Worker cards appear as work is assigned. Scroll the activity bar with the mouse wheel and match the node ID to **Grid**. Select a running worker to tell the orchestrator which assignment your message concerns. Worker messages always steer. Select **Orchestrator** to return to project context and choose **Steer** or **Queue**.

![The n2 card, Grid entry and prompt all identify the Build server assignment to write the endpoint](docs/images/worker-steering.png)

### Share context across computers

Select **Enable shared local task memory** before submitting. The selected orchestrator automatically installs ReactiveMemory on first use and hosts the conversation’s store. The Master and workers use that owner. Open **Memory** to inspect the route and recorded operations. Read-only runs can recall facts. Cloud recall needs separate export consent. Enable memory again for follow-ups and plan a handoff before changing hosts. See [setup, permissions and recovery](https://github.com/ChrisPulman/AgentGrid/wiki/Reactive-memory).

## Navigate the Master

In the development build, **Set up an orchestrator** takes you to the next setup step when no agent leads your tasks. You can draft your first prompt before connecting. The [prompt editor](docs/draft-workflow.md#write-a-prompt) formats Markdown as you type. Paste a web address over selected words to link them or type **@** to add files, goals, skills and MCP servers. Open **Task tools** for workflows, automation and scheduled tasks. Use **More options** under the prompt for drafts, skills, memory, budget, goals and audio. In **Project**, open **Project tools** for less frequent actions. **Suggest title** asks the task’s orchestrator once. Edit the result and select **Use title**, or leave the current title unchanged.

**Settings → General → Connections** groups remote nodes, mobile devices, assistant access and Teams. **Setup help** gives a local tip for the current page. **Ask agent for steps** sends that built-in tip to the displayed agent in a separate read-only request. It can consume provider quota. Review the advice and make any changes yourself.

For keyboard navigation, press **F6** or **Shift+F6** to cycle between regions, **Ctrl+P** to find a file or tab, and **Ctrl+Shift+O** in the composer to toggle more options. Use **⌘** on macOS. See [keyboard navigation](docs/keyboard-and-accessibility.md) for remappable shortcuts and [project terminals](docs/project-terminals.md) for terminal input and limitations.

## Find a feature

The [complete guide index](docs/README.md) groups the detailed instructions by workflow. The [Wiki](https://github.com/ChrisPulman/AgentGrid/wiki) includes screenshots, troubleshooting and worked examples.

| I want to… | Start here |
| --- | --- |
| Choose agents and manage accounts | [Provider setup](docs/agents.md) · [Accounts and presets](docs/accounts-and-generation.md) · [Import a session](docs/issue-42.md) · [Switch provider](docs/issue-7.md#switch-provider-in-place) · [Usage and quotas](docs/fleet-usage.md) |
| Follow work and answer requests | [Activity inbox](docs/activity-inbox.md) · [Drafts and commands](docs/draft-workflow.md) · [Native subagents](docs/native-subagents.md) · [Interactive replies](docs/interactive-replies.md) · [Budgets](docs/issue-16.md) |
| Plan and compare approaches | [Project planning](docs/project-planning.md) · [Project groups](docs/project-groups.md) · [Branch](docs/issue-7.md) · [Compare agents](docs/candidate-comparison.md) · [Restore a checkpoint](docs/issue-6.md) |
| Edit, test and publish | [Workspace panes](docs/workspace-panes.md) · [Notebooks](docs/notebooks.md) · [Terminals](docs/project-terminals.md) · [Git review](docs/git-review.md) · [GitHub and Azure DevOps](docs/repository-workspace.md) · [GitHub and GitLab change requests](docs/change-requests.md) |
| Run a Windows node without a desktop | [Headless service and administrator settings](docs/agents.md#unattended-windows-nodes) |
| Verify a running app | [Workspace browser](docs/workspace-browser.md) · [Forward a service](docs/workspace-services.md) · [Design feedback](docs/design-context.md) · [Computer Use and Browser Use](docs/desktop-context.md) · [Android devices and iOS simulators](docs/test-devices.md) |
| Add capacity | [Pair computers](https://github.com/ChrisPulman/AgentGrid/wiki/Connecting-computers) · [WSL and SSH](docs/remote-nodes.md) · [Cloud jobs](https://github.com/ChrisPulman/AgentGrid/wiki/Cloud-agents) · [Temporary machines](docs/task-machines.md) |
| Work remotely or invite a reviewer | [Trusted clients](docs/trusted-devices.md) · [Android and iOS](docs/mobile.md) · [Browser access](docs/issue-8.md) · [Guest review](docs/guest-review.md) · [Teams setup](docs/teams.md) |
| Automate repeat work | [Schedules and GitHub events](docs/automation-routes.md) · [Workflows](docs/workflows.md) · [Bots](docs/bots.md) · [Service connectors](docs/service-connectors.md) · [CLI](https://github.com/ChrisPulman/AgentGrid/wiki/Command-line) · [GitHub Actions](docs/issue-12.md) |
| Control tools and data | [Assistant access](docs/assistant-access.md) · [Project tools](docs/shared-tools.md) · [Secrets](docs/project-secrets.md) · [Plugins](docs/application-plugins.md) · [Managed settings](docs/managed-settings.md) |
| Maintain the grid | [Keyboard and accessibility](docs/keyboard-and-accessibility.md) · [Background services](https://github.com/ChrisPulman/AgentGrid/wiki/Services) · [Updates](docs/updates.md) · [Diagnostics and repair](docs/diagnostics.md) |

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
| `src/AgentGrid.Mobile`, `mobile/` | Shared companion interface and native Android and iOS hosts. |
| `src/AgentGrid.TeamsRelay` | HTTPS relay for the Teams bot. |
| `tests/AgentGrid.Tests` | TUnit tests for the protocol, engine, desktop models and node. |
| `benchmarks/AgentGrid.Benchmarks` | BenchmarkDotNet measurements. |
| `build/publish.cs` | Native publishing for both programs. |
| `branding` | Hero, logo and application/package artwork. |

</details>

## License

[MIT](LICENSE)
