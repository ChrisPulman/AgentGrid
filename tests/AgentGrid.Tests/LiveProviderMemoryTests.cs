// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Opt-in smoke tests using signed-in local providers and synthetic conversation data.</summary>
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
    internal async Task LocalProviderWritesSyntheticMemory(AgentKind kind)
    {
        using var folder = new TestFolder();
        await using var leader = new TestNode("Synthetic leader");
        await using var master = new TestMaster(leader.Endpoint);
        await master.ReadyAsync();
        var command = kind == AgentKind.Claude ? "claude" : "codex";
        var executable = FindExecutable(OperatingSystem.IsWindows() ? $"{command}.exe" : command);
        const int maximumCpu = 100;
        var settings = new NodeSettings
        {
            Name = $"Live {kind} worker",
            Port = 0,
            DefaultFolder = folder.Path,
            Limits = new(1, maximumCpu, 0, 1, PermissionLevel.AutoEdit),
            Agents = [new() { Kind = kind, Name = "Synthetic live provider", Path = executable }],
        };
        var store = new NodeStore(folder.Path);
        store.SaveSettings(settings);
        var driver = new ObservedDriver(kind == AgentKind.Claude ? new ClaudeDriver() : new CodexDriver());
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
        var (fact, prompt, plan) = SyntheticPlan();
        NodeProfile lead = new(leader.Settings.Id, master.Catalog[0].Id, "Leader", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
        var installation = Array.Find(workerMaster.Catalog, item => item.Kind == kind && item.IsUsable)!;
        NodeProfile remote = new(settings.Id, installation.Id, "Worker", string.Empty, string.Empty, PermissionLevel.Supervised, folder.Path, prompt);
        var request = new TaskRequest(Guid.NewGuid(), plan, [lead], [remote], string.Empty, string.Empty) { SharedMemory = true };
        _ = master.Link.StartTask(request);
        try
        {
            await Wait.UntilAsync(() => master.Observer.GetPhase(request.TaskId) is RunPhase.Completed or RunPhase.Failed, TimeSpan.FromMinutes(RunMinutes));
            await Assert.That(master.Observer.GetText(request.TaskId)).Contains("SYNTHETIC-MEMORY-COMPLETE");
            await Assert.That(master.Observer.GetPhase(request.TaskId)).IsEqualTo(RunPhase.Completed);
            using var deadline = new CancellationTokenSource(Wait.Patience);
            var recalled = await HostCalls.MemoryAsync(master.Link, request.TaskId, "recall", "observatory panels", deadline.Token);
            await Assert.That(recalled).Contains(fact);
            const int expectedTurns = 2;
            await Assert.That(driver.Requests.Count).IsEqualTo(expectedTurns);
            await Assert.That(Array.Exists(driver.Requests.ToArray(), static run => run.Prompt.Contains("Memory request completed", StringComparison.Ordinal))).IsTrue();
            await Assert.That(master.Observer.Approvals).IsEqualTo(0);
            await Assert.That(workerMaster.Observer.Approvals).IsEqualTo(0);
        }
        finally
        {
            master.Link.CancelRun(request.TaskId);
        }
    }

    /// <summary>Builds the self-contained synthetic task without any project context.</summary>
    /// <returns>The expected fact, instructions and task plan.</returns>
    private static (string Fact, string Prompt, string Plan) SyntheticPlan()
    {
        const string fact = "The observatory panels use cobalt ceramic insulation.";
        const string prompt = "Use the shared memory response protocol. No tools, files, network or shell commands. "
            + "If the current user message includes Memory request completed, answer only SYNTHETIC-MEMORY-COMPLETE. "
            + "Otherwise respond only with the JSON object from the memory instructions, using operation remember and this exact text: " + fact;
        var plan = FakeDriver.PlanMark + System.Text.Json.JsonSerializer.Serialize(new
        {
            tasks = new[] { new { id = "memory", node = "n1", prompt = "Remember the observatory panels fact using the provided JSON protocol." } },
        });
        return (fact, prompt, plan);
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
