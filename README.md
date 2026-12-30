<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="branding/hero-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="branding/hero-light.png">
    <img src="branding/hero-light.png" alt="AgentGrid — One grid. Every agent." width="640">
  </picture>
</p>

**[Download AgentGrid](https://github.com/ChrisPulman/AgentGrid/releases)** · [Installation guide](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started) · [User wiki](https://github.com/ChrisPulman/AgentGrid/wiki) · [Troubleshooting](https://github.com/ChrisPulman/AgentGrid/wiki/Troubleshooting)

**AgentGrid brings Claude Code, OpenAI Codex, GitHub Copilot and other coding agents into one desktop workspace.** Start with one agent on your computer. When you have more work to share, let one agent lead and others help, even across different computers.

## What's new in AgentGrid 0.8.0

| If you want to… | Start here |
| --- | --- |
| Pick up work with a second account | Create a [lightweight Codex or Claude profile](docs/agents.md#lightweight-account-profiles). Sign in separately and choose which profiles can lead or help before starting the task. |
| Keep a computer free during working hours | Set [days and hours](docs/remote-nodes.md#set-weekly-availability) in **Settings → Nodes**. Check the platform in Grid and designate a [lower-cost model](docs/remote-nodes.md#choose-a-lower-cost-model-for-routine-work) for routine assignments. |
| Take a repository from clone to review | Open [GitHub or Azure DevOps](docs/repository-workspace.md) from the project picker. Inspect a pull request, review its changes and check the build. [Verify the Git account](docs/git-review.md#commit-and-pull-request-identity) on the host that will publish. |
| Give a task more context | Type **@** for files, folders, goals, plans and available tools. [Markdown formats as you type](docs/draft-workflow.md#write-a-prompt). Record, play and [review a voice clip](docs/dictation.md) with the bundled audio controls. Local speech recognition uses Whisper. |
| Check the app you just built | Choose a [test device](docs/test-devices.md) for the task or approve a specific [window or local browser target](docs/desktop-context.md). Inspect the result before sharing it. |
| Review work away from your desk | [Install the signed Android companion](docs/mobile-android.md), then scan a single-use pairing code from **Settings → General → Connections → Mobile devices**. |

**Upgrading from 0.7.0?** Both versions use protocol 5. Finish active work, update the Master, then check the version on each participating node. Keep the packaged libraries beside the executables. [Upgrade and recovery](docs/updates.md) · [Full 0.8.0 guide](docs/release-0.8.0.md) · [All feature guides](docs/README.md)

## Get started

You need one computer and a [supported coding agent](https://github.com/ChrisPulman/AgentGrid/wiki/Agents). Use your existing agent account. The native downloads run without the .NET SDK.

1. **[Download AgentGrid 0.8.0](https://github.com/ChrisPulman/AgentGrid/releases)** for [Windows](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started#windows) or [Linux](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started#linux) on x64 or ARM64, or [macOS on Apple silicon](https://github.com/ChrisPulman/AgentGrid/wiki/Getting-started#macos).
2. **Open AgentGrid** and go to **Settings → This computer**. Enable your agent or choose **Install agents…**. Sign in to the agent in a terminal as the same user who runs AgentGrid.
3. **Choose a leader.** In **Settings → Nodes**, set the agent’s access to `ReadOnly` for this walkthrough. In **Settings → Orchestrators**, add that agent as the first entry.
4. **Open a project folder**, paste the prompt below and press **Enter** or choose **Start**. Use **Shift+Enter** for a new line.

> Where does this project start? Trace one request or user action through the code. Show me the files I should read first and explain how they fit together. Leave the files unchanged.

Open the files the agent cites and compare them with its explanation. For a first edit, switch to [Supervised access](https://github.com/ChrisPulman/AgentGrid/wiki/Settings#access) if your agent supports it and the computer allows it. Ask for a small change, then inspect the diff in **Project**.

For a first supervised task, ask for a health check endpoint, tests and a README entry. Review each command request before approving it.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/guide-task-dark.png">
  <img src="docs/images/guide-task.png" alt="A supervised health check with a pending request to run tests on the build server" width="100%">
</picture>

## From prompt to code review

![Typing @ in the Master opens a keyboard-navigable menu of files, folders, goals, plans and available tools](docs/images/prompt-mentions-080.png)

Type a few letters to narrow the menu. Use **↑** or **↓** to move, **Enter** to choose and **Esc** to dismiss. To link existing words, select them and paste a web address.

- **Give the agent context.** Press **Ctrl+Shift+D** anywhere in the Master to [start dictating](docs/dictation.md), then press it again to stop. Use **Ctrl+Shift+F** in the prompt to [include specific lines from a project file](https://github.com/ChrisPulman/AgentGrid/wiki/Project-references). You can also send a selection from [VS Code or JetBrains](https://github.com/ChrisPulman/AgentGrid/wiki/Editor-integrations).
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

New tasks in the Master use local memory by default. To opt out, clear **Enable shared local task memory** before submitting. For a running task, use **Details → Memory** to enable local memory or separately approve sharing with cloud agents. The selected orchestrator automatically installs ReactiveMemory on first use and hosts the conversation’s store. The Master and workers use that owner. Open **Memory** to inspect the route and recorded operations. Read-only runs can recall facts. Cloud recall needs separate export consent. Review cloud access for each follow-up and plan a handoff before changing hosts. See [setup, permissions and recovery](https://github.com/ChrisPulman/AgentGrid/wiki/Reactive-memory).

## Navigate the Master

**Set up an orchestrator** takes you to the next setup step when no agent leads your tasks. You can draft your first prompt before connecting. The [prompt editor](docs/draft-workflow.md#write-a-prompt) formats Markdown as you type. Paste a web address over selected words to link them or type **@** to add files, goals, skills and MCP servers. Open **Task tools** for workflows, automation and scheduled tasks. Use **More options** under the prompt for drafts, skills, memory, budget, goals and audio. In **Project**, open **Project tools** for less frequent actions. **Suggest title** asks the task’s orchestrator once. Edit the result and select **Use title**, or leave the current title unchanged.

Pin either sidebar or drag its inside edge to resize it. With a single workspace open, the content has more room. **Settings → General → Connections** groups remote nodes, mobile devices, assistant access and Teams. **Setup help** gives a local tip for the current page. **Ask agent for steps** sends that built-in tip to the displayed agent in a separate read-only request. It can consume provider quota. Review the advice and make any changes yourself.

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
