# AgentGrid

[![ci](https://github.com/ChrisPulman/AgentGrid/actions/workflows/ci.yml/badge.svg)](https://github.com/ChrisPulman/AgentGrid/actions/workflows/ci.yml)

AgentGrid runs coding agents such as Claude Code and OpenAI Codex as one team, on this computer and on others.
You give a task to an orchestrator. It plans the work, hands parts of it to the other nodes, and gives you the result.

Everything is C# on .NET 11, published ahead of time as native programs for Windows, Linux and macOS.

## Words

| Word | Meaning |
| --- | --- |
| Master | The desktop program you type tasks into. |
| Host | A computer that runs `agentgrid-node`. |
| Node | One agent on a host, such as Claude Code or Codex. A host can have any number of them. |
| Orchestrator | The node that leads a task. You choose it, and you can choose others that take over if it is lost. |

## Start

1. On each computer that has agents, run `agentgrid-node setup` and answer the questions.
2. If another computer should use its agents, run `agentgrid-node listen 0.0.0.0`.
3. Run `agentgrid-node install` to keep the node running in the background. This is a Windows service, a systemd service on Linux, and a launchd agent on macOS.
4. Run `agentgrid-node pair` to create a one-time code. In AgentGrid on the other computer, open **Settings**, **Computers** and paste the line it shows.

AgentGrid also finds the agents of the computer it runs on. Without an installed service they stop when you close it.

**Settings** has everything you can configure: the orchestrators and their order, computers and their limits, the model and access of each node, and the agents of this computer. On a computer without a screen, run `agentgrid-node help` to see the same options as commands.

## How a task runs

1. The orchestrator gets your prompt and a list of the nodes: their model, load, skills, MCP servers and usage limits.
2. It answers with a plan. Each part goes to the node it names, or to the best free one.
3. Nodes report their progress all the time. A part moves to another node when its host is lost for too long, runs short of memory, or its subscription reaches a usage limit. If no other node is free, the orchestrator does the work itself.
4. The orchestrator gets the results and either plans more or answers you.

The other orchestrators keep a copy of the state. When the first one is lost, the next one goes on from there.

## Projects

Choose **Open** to use a folder of any host, or to clone a repository into it. The **Project** tab then shows branches and changed files. You can commit, fetch, pull, push, merge, solve conflicts, and work with pull requests.

- Every node works on its own copy of the project, so nodes never disturb each other or your folder.
- The orchestrator merges the results into your folder. It never commits them, so you can look at them first.
- Changes that do not fit together are marked in the files. **Let the grid solve it** hands them to the agents.

Hosts need Git 2.40 or newer. Pull requests need the [GitHub command line](https://cli.github.com), signed in on the host that has the project.

Ignored files, submodules and Git LFS content are not part of the copies. An orchestrator needs a folder of the project on its own host.

## Prompts

Paste or drop text, images and files into the prompt. Long text becomes a file. AgentGrid sends the files to every host that works on the task.

**Skills and MCP** lists what the agents of the grid have. Work that needs a skill goes to a node that has it. A node without it skips the skill and says so.

## What a master cannot change

- Agents keep their own settings, sign-ins, skills and MCP servers. AgentGrid reads what they offer and never writes to them.
- The limits in `node.json` belong to the host. A master can only make them stricter.
- A host starts agents only while it has enough free memory and processor time, whatever the master asks for.
- Agents ask before they change something, up to the access level that the host allows.

## Security

Connections use TLS with a certificate that is pinned when you pair. A code works once, for ten minutes. Every master has its own token, which `agentgrid-node revoke` removes.

A paired master can run agents on the host with the rights of the user who installed it, so pair only your own computers. To reach a host across the internet, use a private network such as Tailscale instead of opening a port.

## Build

```
dotnet build AgentGrid.slnx
dotnet test --project tests/AgentGrid.Tests
dotnet run build/publish.cs
```

The last command writes the native programs for this system to `artifacts`. `benchmarks` measures the parts that run for every message.

| Folder | Content |
| --- | --- |
| `src/AgentGrid.Core` | Messages between hosts, the client and the pairing. |
| `src/AgentGrid.Engine` | Agents, limits, projects and the orchestrator. |
| `src/AgentGrid.Node` | The node program and its services. |
| `src/AgentGrid.App` | The desktop program. |

## Thanks

[T3 Code](https://github.com/pingdotgg/t3code) showed how to link hosts: the host owns its agents and sign-ins, one-time pairing links, sessions that can be revoked, and limits that a client can only tighten.

## License

[MIT](LICENSE)
