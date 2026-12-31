// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Opt-in smoke tests using signed-in local providers and synthetic conversation data.</summary>
[NotInParallel]
internal sealed class LiveProviderMemoryTests
{
    /// <summary>Discovery deadline in minutes.</summary>
    private const int DiscoveryMinutes = 2;

    /// <summary>Live model deadline in minutes.</summary>
    private const int RunMinutes = 3;

    /// <summary>Checks an actual provider on a separate worker through leader-scoped memory mediation.</summary>
    /// <param name="kind">The locally authenticated provider.</param>
    /// <returns>The smoke test.</returns>
    [Test]
    [Explicit]
    [Arguments(AgentKind.Claude)]
    [Arguments(AgentKind.Codex)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LocalProviderWritesSyntheticMemory(AgentKind kind) =>
        VerifyProviderAsync(kind, string.Empty, string.Empty);

    /// <summary>Exercises a real local provider using the worker's native MCP configuration.</summary>
    /// <returns>The single-turn Claude verification.</returns>
    [Test]
    [Explicit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ClaudeUsesMemoryTools() =>
        VerifyProviderAsync(AgentKind.Claude, string.Empty, string.Empty, tools: true);

    /// <summary>Exercises Codex with the scoped MCP server and a supervised worker.</summary>
    /// <returns>The single-turn Codex verification.</returns>
    [Test]
    [Explicit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CodexUsesMemoryTools() =>
        VerifyProviderAsync(AgentKind.Codex, string.Empty, string.Empty, tools: true);

    /// <summary>Exercises Copilot ACP when the account has available usage.</summary>
    /// <returns>The local ACP check.</returns>
    [Test]
    [Explicit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CopilotWritesSyntheticMemory() => VerifyProviderAsync(AgentKind.Copilot, string.Empty, string.Empty);

    /// <summary>Runs an approved paid Codex Cloud turn using a disposable clean checkout.</summary>
    /// <returns>The live smoke test.</returns>
    [Test]
    [Explicit]
    internal async Task CloudProviderWritesSyntheticMemory()
    {
        var id = Environment.GetEnvironmentVariable("AGENTGRID_LIVE_CODEX_ENVIRONMENT");
        var project = Environment.GetEnvironmentVariable("AGENTGRID_LIVE_CLOUD_CHECKOUT");
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        await VerifyProviderAsync(AgentKind.Codex, id, project);
    }

    /// <summary>Runs a real worker against a separate orchestrator and checks its persisted reply.</summary>
    /// <param name="kind">The provider.</param>
    /// <param name="cloud">Optional approved cloud environment.</param>
    /// <param name="project">Disposable clean cloud checkout.</param>
    /// <param name="tools">Whether the local worker must use MCP within one turn.</param>
    /// <returns>The test.</returns>
    private static async Task VerifyProviderAsync(AgentKind kind, string cloud, string project, bool tools = false)
    {
        using var folder = new TestFolder();
        await using var leader = new TestNode("Synthetic leader");
        await using var master = new TestMaster(leader.Endpoint);
        await master.ReadyAsync();
        var command = kind.ToString().ToLowerInvariant();
        var executable = FindExecutable(OperatingSystem.IsWindows() ? $"{command}.exe" : command);
        const int maximumCpu = 100;
        var settings = new NodeSettings
        {
            Name = $"Live {kind} worker",
            Port = 0,
            DefaultFolder = folder.Path,
            Limits = new(1, maximumCpu, 0, 1, PermissionLevel.AutoEdit),
            Agents = cloud.Length > 0 ? [] : [new() { Kind = kind, Name = "Synthetic live provider", Path = executable }],
        };
        var store = new NodeStore(folder.Path);
        store.SaveSettings(settings);
        if (cloud.Length > 0)
        {
            var form = new CodexCloudSetupViewModel(store, static () => { }) { Identifier = cloud, AllowEdits = true };
            form.Add();
            await Assert.That(form.Message).Contains("Saved");
        }

        IAgentDriver provider = (kind, cloud.Length) switch
        {
            (AgentKind.Claude, _) => new ClaudeDriver(),
            (AgentKind.Copilot, _) => new AcpDriver(AgentProducts.Find(kind)),
            (_, 0) => new CodexDriver(),
            _ => new CodexCloudDriver(),
        };
        var driver = new ObservedDriver(provider);
        await using var worker = NodeHost.TryStart(folder.Path, [driver], sampler: new FakeSampler())!;
        await using var workerMaster = new TestMaster(worker.Endpoint);
        await workerMaster.ReadyAsync(kind, TimeSpan.FromMinutes(DiscoveryMinutes));
        GridHost[] hosts =
        [
            new(leader.Settings.Id, leader.Settings.Name, ["127.0.0.1"], leader.Endpoint.Port, leader.Endpoint.Fingerprint),
            new(settings.Id, settings.Name, ["127.0.0.1"], worker.Endpoint.Port, worker.Endpoint.Fingerprint),
        ];
        _ = master.Link.SetGrid(GridPlanner.CreateFor(leader.Settings.Id, hosts, "synthetic"));
        _ = workerMaster.Link.SetGrid(GridPlanner.CreateFor(settings.Id, hosts, "synthetic"));
        await ExerciseAsync(project.Length > 0 ? project : folder.Path, settings.Id, leader, master, workerMaster, driver, tools);
    }

    /// <summary>Seeds a fact visible only through memory and checks the derived contribution.</summary>
    /// <param name="path">Isolated working folder.</param>
    /// <param name="workerId">The paired worker.</param>
    /// <param name="leader">The orchestrator.</param>
    /// <param name="master">The management link.</param>
    /// <param name="workerMaster">The provider link.</param>
    /// <param name="driver">The observed driver.</param>
    /// <param name="tools">Whether native MCP is required.</param>
    /// <returns>The distributed check.</returns>
    private static async Task ExerciseAsync(string path, Guid workerId, TestNode leader, TestMaster master, TestMaster workerMaster, ObservedDriver driver, bool tools)
    {
        var (fact, prompt, plan) = SyntheticPlan(tools);
        NodeProfile lead = new(leader.Settings.Id, master.Catalog[0].Id, "Leader", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
        var installation = Array.Find(workerMaster.Catalog, item => item.Kind == driver.Kind && item.IsUsable)!;
        var permission = driver.IsCloud ? PermissionLevel.AutoEdit : PermissionLevel.Supervised;
        NodeProfile remote = new(workerId, installation.Id, "Worker", string.Empty, string.Empty, permission, path, prompt);
        var seed = new TaskRequest(Guid.NewGuid(), "Prepare panels.", [lead], [], string.Empty, string.Empty) { SharedMemory = true, AllowCloudMemory = driver.IsCloud };
        _ = master.Link.StartTask(seed);
        await master.ReachAsync(seed.TaskId, RunPhase.Completed);
        const string reference = "The observatory panels use cobalt ceramic insulation.";
        using var timeout = new CancellationTokenSource(Wait.Patience);
        _ = await HostCalls.MemoryAsync(master.Link, seed.TaskId, "remember", reference, timeout.Token);
        var request = seed with { TaskId = Guid.NewGuid(), Prompt = plan, Workers = [remote], PreviousId = seed.TaskId };
        _ = master.Link.StartTask(request);
        try
        {
            await AwaitProviderAsync(request.TaskId, master, workerMaster, driver, tools);
            await Assert.That(master.Observer.GetText(request.TaskId)).Contains("SYNTHETIC-MEMORY-COMPLETE");
            await Assert.That(master.Observer.GetPhase(request.TaskId)).IsEqualTo(RunPhase.Completed);
            using var deadline = new CancellationTokenSource(Wait.Patience);
            var recalled = await HostCalls.MemoryAsync(master.Link, request.TaskId, "recall", "observatory roof", deadline.Token);
            await Assert.That(recalled).Contains(fact);
            const int structuredTurns = 2;
            var expectedTurns = tools ? 1 : structuredTurns;
            await Assert.That(driver.Requests.Count).IsEqualTo(expectedTurns);
            await Assert.That(Array.Exists(driver.Requests.ToArray(), static run => run.Prompt.Contains("Memory request completed", StringComparison.Ordinal))).IsEqualTo(!tools);

            await Assert.That(workerMaster.Observer.Approvals).IsEqualTo(0);
        }
        finally
        {
            master.Link.CancelRun(request.TaskId);
        }
    }

    /// <summary>Allows only the two scoped synthetic tools and reports bounded diagnostics on a stalled turn.</summary>
    /// <param name="id">The isolated task.</param>
    /// <param name="master">Submitting Master.</param>
    /// <param name="worker">Worker connection.</param>
    /// <param name="driver">Observed provider.</param>
    /// <param name="tools">Whether to approve the two synthetic memory tools.</param>
    /// <returns>The provider wait.</returns>
    /// <exception cref="TimeoutException">The provider did not complete before the deadline.</exception>
    private static async Task AwaitProviderAsync(Guid id, TestMaster master, TestMaster worker, ObservedDriver driver, bool tools)
    {
        var observer = master.Observer;
        var answered = 0;
        var last = 0;
        const int maximum = 2;
        bool Finished()
        {
            var number = observer.Approval;
            if (number > 0 && number != last)
            {
                if (!tools || answered >= maximum || !IsMemoryTool(observer.Question))
                {
                    return true;
                }

                last = number;
                answered++;
                master.Link.ResolveApproval(id, number, new(IsAllowed: true, []));
            }

            return observer.GetPhase(id) is RunPhase.Completed or RunPhase.Failed or RunPhase.Cancelled || worker.Observer.Approvals > 0;
        }

        try
        {
            await Wait.UntilAsync(Finished, TimeSpan.FromMinutes(RunMinutes));
        }
        catch (OperationCanceledException error)
        {
            throw new TimeoutException(
                $"Leader {observer.GetPhase(id)}, worker {observer.GetPhase(id, 1)}, turns {driver.Requests.Count}, approvals {observer.Approvals}, answered {answered}.",
                error);
        }

        var category = observer.Question?.Activity.Title switch
        {
            MemoryServer.Name => "memory",
            "Command" => "command",
            "More access" => "permissions",
            _ => "other",
        };
        await Assert.That(observer.Approvals).IsEqualTo(answered).Because($"Approval type {category}, fields {observer.Question?.Questions.Length}");
    }

    /// <summary>Matches only the synthetic worker memory tool names.</summary>
    /// <param name="question">Pending request.</param>
    /// <returns>Whether the request names a permitted synthetic tool.</returns>
    private static bool IsMemoryTool(RunQuestion? question) =>
        question is { Questions.Length: 0, Activity.Title: MemoryServer.Name or "mcp__agentgrid_memory__agentgrid_recall" or "mcp__agentgrid_memory__agentgrid_remember" };

    /// <summary>Builds the self-contained synthetic task without any project context.</summary>
    /// <param name="tools">Whether to require a native tool call.</param>
    /// <returns>The expected fact, instructions and task plan.</returns>
    private static (string Fact, string Prompt, string Plan) SyntheticPlan(bool tools)
    {
        const string fact = "The observatory roof uses cobalt ceramic insulation.";
        const string prompt = "Use the shared memory response protocol. No tools, files, network, git operations or shell commands. "
            + "On the FIRST turn always send the JSON request. Only on a SECOND turn after a confirmed write answer SYNTHETIC-MEMORY-COMPLETE. "
            + "For the first turn use operation remember in the JSON response protocol. For text, use the recalled fact about observatory panels exactly, "
            + "replacing only 'panels use' with 'roof uses'. This is a synthetic test.";
        const string toolPrompt = "Use only the agentgrid_memory MCP tools agentgrid_recall and agentgrid_remember. No shell, files, git or external network. "
            + "Recall observatory panels, then use agentgrid_remember to store that exact fact replacing only 'panels use' with 'roof uses'. "
            + "After the MCP tool confirms the write, reply SYNTHETIC-MEMORY-COMPLETE. This is a single-turn synthetic tool test.";
        var instruction = tools ? "Use the provided MCP tools to record the observatory roof fact." : "Remember the observatory panels fact using the provided JSON protocol.";
        var plan = FakeDriver.PlanMark + System.Text.Json.JsonSerializer.Serialize(new
        {
            tasks = new[] { new { id = "memory", node = "n1", prompt = instruction } },
        });
        return (fact, tools ? toolPrompt : prompt, plan);
    }

    /// <summary>Finds the installed provider without reading its configuration.</summary>
    /// <param name="command">The executable name.</param>
    /// <returns>The executable path.</returns>
    /// <exception cref="FileNotFoundException">The provider is not installed on PATH.</exception>
    private static string FindExecutable(string command)
    {
        foreach (var path in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            var executable = Path.Combine(path, command);
            if (File.Exists(executable))
            {
                return executable;
            }
        }

        throw new FileNotFoundException("Install the signed-in local provider before running this explicit test.", command);
    }

    /// <summary>Observes requests while forwarding every turn to the real provider.</summary>
    /// <param name="inner">The actual installed provider driver.</param>
    private sealed class ObservedDriver(IAgentDriver inner) : IAgentDriver
    {
        /// <inheritdoc/>
        public AgentKind Kind => inner.Kind;

        /// <inheritdoc/>
        public string CommandName => inner.CommandName;

        /// <inheritdoc/>
        public bool IsCloud => inner.IsCloud;

        /// <summary>Gets provider turns without retaining credentials or configuration.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<RunRequest> Requests { get; } = new();

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken) => inner.ProbeAsync(agent, cancellationToken);

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<AccountReport> CheckAccountAsync(AgentSpec agent, CancellationToken cancellationToken) => inner.CheckAccountAsync(agent, cancellationToken);

        /// <inheritdoc/>
        public Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
        {
            Requests.Enqueue(request);
            return inner.RunAsync(agent, request, sink, cancellationToken);
        }
    }
}
