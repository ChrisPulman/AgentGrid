# AgentGrid

AgentGrid runs coding agents such as Claude Code and OpenAI Codex as one team, on this computer and on others.
You give a task to an orchestrator. It plans the work, hands parts of it to the other nodes, and gives you the result.

Everything is C# on .NET 11, published ahead of time as native programs for Windows, Linux and macOS.

## Build

```
dotnet build AgentGrid.slnx
dotnet test --project tests/AgentGrid.Tests
dotnet run build/publish.cs
```

The last command writes the native programs for this system to `artifacts`.

## Start

1. On each computer that has agents, run `agentgrid-node setup` and answer the questions.
2. Run `agentgrid-node install` to keep the node running in the background.
3. On another computer, run `agentgrid-node pair` and paste the line it shows into **Add host** in AgentGrid.
