# Verifying worker memory access

Run these TUnit checks from the repository root with the .NET SDK configured for AgentGrid.

```sh
dotnet test --solution AgentGrid.slnx --treenode-filter '/*/*/(ManagedPolicyTests|WorkerMemoryToolTests|MemoryBridgeTests|CloudAgentTests)/*'
```

`WorkerMemoryToolTests` runs a Master and paired nodes with scripted drivers. Each provider identity gets a writable worker and a read-only worker on separate connections. The test client uses the task's loopback MCP endpoints to check tool discovery, shared recall, a contribution visible to the Master, rejection of read-only writes and listener shutdown after cancellation. ReactiveMemory runs on the selected orchestrator.

`ManagedPolicyTests` checks that machine policy can veto cloud memory even when a task opts in. A task without memory can still use the same simulated hosted provider.

These checks exercise the real memory service and AgentGrid transport. They do not require signed-in providers, spend cloud credits or validate vendor CLI behavior. Treat each endpoint as a temporary credential and keep it out of logs.
