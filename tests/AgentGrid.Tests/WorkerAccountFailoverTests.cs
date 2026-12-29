// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises replacement accounts without moving a worker out of its workspace.</summary>
internal sealed class WorkerAccountFailoverTests
{
    /// <summary>The exhausted selected account.</summary>
    private const string Primary = "Primary";

    /// <summary>The selected replacement account.</summary>
    private const string Backup = "Backup";

    /// <summary>A partial edit made before the usage limit.</summary>
    private const string PartialFile = "in-progress.txt";

    /// <summary>A distinct selected installation on the same host receives public progress with a fresh session.</summary>
    /// <param name="hasProject">Whether the task uses a separate Git workspace.</param>
    /// <returns>The routing assertions.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task SelectedSameHostAccountReceivesProgress(bool hasProject)
    {
        using var folder = new TestFolder();
        using var repository = hasProject ? await TestRepository.CreateAsync() : null;
        NodeStore store = new(folder.Path);
        LocalAgent[] agents =
        [
            new() { Kind = AgentKind.Claude, Name = "Leader", Path = "fake" },
        ];
        NodeSettings settings = new() { Name = "Accounts", Port = 0, DefaultFolder = folder.Path, Agents = agents };
        foreach (var name in new[] { Primary, Backup })
        {
            settings = AccountProfiles.Create(store, settings, AgentKind.Claude, name, Environment.ProcessPath);
            settings = SettingsEditor.EnableAgent(settings, name, isEnabled: true)!;
        }

        store.SaveSettings(settings);
        FakeDriver driver = new() { TurnDriver = new LimitedAccountDriver() };
        await using var host = NodeHost.TryStart(folder.Path, [driver], sampler: new FakeSampler())!;
        await using var master = new TestMaster(host.Endpoint);
        await master.ReadyAsync();
        await Wait.UntilAsync(() => master.Catalog.Length == settings.Agents.Length && Array.TrueForAll(master.Catalog, static agent => agent.IsUsable));
        NodeProfile Profile(string name)
        {
            var agent = Array.Find(master.Catalog, item => item.Name == name)!;
            return new(settings.Id, agent.Id, name, FakeDriver.Model, "low", PermissionLevel.Supervised, folder.Path, string.Empty);
        }

        TaskRequest request = new(
            Guid.NewGuid(),
            FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"alpha"}]}""",
            [Profile("Leader")],
            [Profile(Primary), Profile(Backup)],
            string.Empty,
            string.Empty);
        if (repository is not null)
        {
            request = request with { Project = new(Guid.NewGuid(), "Workspace", string.Empty, [new(settings.Id, repository.Root)]) };
        }

        _ = master.Link.StartTask(request);
        await master.ReachAsync(request.TaskId, RunPhase.Completed);
        var attempts = driver.Requests.ToArray();
        var backup = Array.Find(attempts, static attempt => attempt.AgentName == Backup)!;
        await Assert.That(backup).IsNotNull();
        await Assert.That(backup.Prompt).Contains("Retained public progress");
        await Assert.That(backup.Prompt).DoesNotContain("Private reasoning");
        await Assert.That(backup.SessionId).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository?.Root ?? folder.Path, PartialFile))).IsEqualTo(Backup);
        await Assert.That(Array.FindAll(attempts, static attempt => attempt.AgentName == Primary).Length).IsEqualTo(1);
    }

    /// <summary>Same-host replacements cannot gain access or silently select another folder.</summary>
    /// <param name="permission">Replacement access.</param>
    /// <param name="folder">Replacement workspace.</param>
    /// <param name="expected">Whether it preserves the original boundary.</param>
    /// <returns>The boundary assertion.</returns>
    [Test]
    [Arguments(PermissionLevel.Supervised, "workspace", true)]
    [Arguments(PermissionLevel.ReadOnly, "workspace", true)]
    [Arguments(PermissionLevel.Full, "workspace", false)]
    [Arguments(PermissionLevel.Supervised, "another-project", false)]
    internal async Task ReplacementPreservesScope(PermissionLevel permission, string folder, bool expected)
    {
        NodeProfile original = new(Guid.NewGuid(), "account-a", "A", string.Empty, string.Empty, PermissionLevel.Supervised, "workspace", string.Empty);
        var candidate = original with { InstallationId = "account-b", Permission = permission, WorkingDirectory = folder };
        TaskState state = new() { Request = new(Guid.NewGuid(), "task", [original], [candidate], string.Empty, string.Empty) };
        SubTaskState task = new() { Worker = original, IsUsageRetry = true };
        await Assert.That(task.CanRetryOn(candidate, state)).IsEqualTo(expected);
    }

    /// <summary>Reports quota exhaustion after both public and private output.</summary>
    private sealed class LimitedAccountDriver : IAgentDriver
    {
        /// <summary>The ordinary scripted provider used for successful turns.</summary>
        private readonly FakeDriver _normal = new();

        /// <inheritdoc/>
        public AgentKind Kind => AgentKind.Claude;

        /// <inheritdoc/>
        public string CommandName => _normal.CommandName;

        /// <inheritdoc/>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken) => _normal.ProbeAsync(agent, cancellationToken);

        /// <inheritdoc/>
        public async Task<RunOutcome> RunAsync(AgentSpec agent, RunRequest request, IRunSink sink, CancellationToken cancellationToken)
        {
            var file = Path.Combine(request.WorkingDirectory, PartialFile);
            if (agent.Name == Backup && File.Exists(file) && await File.ReadAllTextAsync(file, cancellationToken) == Primary)
            {
                await File.WriteAllTextAsync(file, Backup, cancellationToken);
            }

            if (agent.Name != Primary)
            {
                return await _normal.RunAsync(agent, request, sink, cancellationToken);
            }

            await File.WriteAllTextAsync(file, Primary, cancellationToken);
            sink.Started();
            sink.Session("private-primary-session");
            sink.Text(OutputChannel.Answer, "Retained public progress"u8);
            sink.Text(OutputChannel.Reasoning, "Private reasoning"u8);
            return new(RunFailure.UsageLimit, "Usage exhausted", 0) { Account = AccountState.UsedUpForNow };
        }
    }
}
