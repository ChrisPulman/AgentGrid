// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Compression;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Settings;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises conversation memory through authenticated connections to real hosts.</summary>
internal sealed class DistributedMemoryTests
{
    /// <summary>Name of the original orchestrator host.</summary>
    private const string PrimaryHost = "Primary";

    /// <summary>Health label for a successful query.</summary>
    private const string LastRecall = "Last successful operation: recall at";

    /// <summary>Stores reviewed information.</summary>
    private const string Remember = "remember";

    /// <summary>Query for the stored fact.</summary>
    private const string Panels = "observatory panels";

    /// <summary>Maximum wait for a host call.</summary>
    private const int DeadlineSeconds = 30;

    /// <summary>Timeout including process startup and restart.</summary>
    private const int LiveSeconds = 180;

    /// <summary>Expected status value.</summary>
    private const string StatusValue = "status";

    /// <summary>Expected empty store status.</summary>
    private const string EmptyStore = "Stored records: 0";

    /// <summary>Expected recall value.</summary>
    private const string RecallValue = "recall";

    /// <summary>Expected cobalt ceramic value.</summary>
    private const string CobaltCeramic = "cobalt ceramic";

    /// <summary>Expected clear value.</summary>
    private const string ClearValue = "clear";

    /// <summary>The fact exchanged by three separate node processes.</summary>
    private const string PanelFact = "The observatory panels use cobalt ceramic insulation.";

    /// <summary>Restoring a stopped node preserves the Master pairing, conversation and writable memory.</summary>
    /// <returns>The recovery checks with temporary data and the actual memory server.</returns>
    [Test]
    internal async Task StoppedNodeBackupRestoresConversation()
    {
        using var workspace = new TestFolder();
        const int Slots = 2;
        const int CpuLimit = 100;
        await using var backup = new MemoryStream();
        var task = Guid.NewGuid();
        NodeEndpoint paired;
        using (var original = new TestFolder())
        {
            var settings = new NodeSettings
            {
                Name = "Recovery host",
                DefaultFolder = workspace.Path,
                Port = 0,
                Agents = [new() { Kind = AgentKind.Claude, Name = "Recovery agent", Path = "fake" }],
                Limits = new(Slots, CpuLimit, 0, 1, PermissionLevel.AutoEdit),
            };
            new NodeStore(original.Path).SaveSettings(settings);
            await using (var node = NodeHost.TryStart(original.Path, [new FakeDriver()], sampler: new FakeSampler())!)
            {
                paired = node.Endpoint;
                await using var master = new TestMaster(paired);
                await master.ReadyAsync();
                var agent = master.Catalog[0];
                var leader = new NodeProfile(settings.Id, agent.Id, agent.Name, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
                var request = new TaskRequest(task, "Prepare an inspection", [leader], [], string.Empty, string.Empty) { SharedMemory = true };
                _ = master.Link.StartTask(request);
                await master.ReachAsync(task, RunPhase.Completed);
                using var timeout = new CancellationTokenSource(Wait.Patience);
                _ = await HostCalls.MemoryAsync(master.Link, task, Remember, PanelFact, timeout.Token);
            }

            await ZipFile.CreateFromDirectoryAsync(original.Path, backup);
        }

        using var recovered = new TestFolder();
        backup.Position = 0;
        await ZipFile.ExtractToDirectoryAsync(backup, recovered.Path);
        await using var restored = NodeHost.TryStart(recovered.Path, [new FakeDriver()], sampler: new FakeSampler())!;
        await using var owner = new TestMaster(paired with { Port = restored.Endpoint.Port });
        await owner.ReadyAsync();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, task, RecallValue, Panels, deadline.Token)).Contains(PanelFact);
        const string Revision = "The observatory roof is reinforced with titanium beams.";
        _ = await HostCalls.MemoryAsync(owner.Link, task, Remember, Revision, deadline.Token);
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, task, RecallValue, "titanium beams", deadline.Token)).Contains(Revision);
    }

    /// <summary>Different paired masters cannot administer or inherit each other's task memory.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MemoryAdministrationRequiresTheSubmittingMaster()
    {
        await using var grid = await TestGrid.StartAsync("Leader");
        var node = grid.Nodes[0];
        var owner = grid.Masters[0];
        var token = Secrets.CreateToken();
        node.Store.SaveMasters([new("Other", Secrets.Hash(token), DateTimeOffset.UnixEpoch)]);
        await using var other = new TestMaster(node.Endpoint with { Token = token });
        await other.ReadyAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(LiveSeconds));
        var first = grid.Create("Start", [0], []) with { SharedMemory = true };
        _ = owner.Link.StartTask(first);
        await owner.ReachAsync(first.TaskId, RunPhase.Completed);
        _ = await HostCalls.MemoryAsync(owner.Link, first.TaskId, Remember, PanelFact, timeout.Token);

        await Assert.That(() => HostCalls.MemoryAsync(other.Link, first.TaskId, StatusValue, string.Empty, timeout.Token)).Throws<InvalidOperationException>();
        await Assert.That(() => HostCalls.MemoryAsync(other.Link, first.TaskId, RecallValue, Panels, timeout.Token)).Throws<InvalidOperationException>();
        await Assert.That(() => HostCalls.MemoryAsync(other.Link, first.TaskId, Remember, PanelFact, timeout.Token)).Throws<InvalidOperationException>();
        await Assert.That(() => HostCalls.MemoryAsync(other.Link, first.TaskId, ClearValue, ClearValue, timeout.Token)).Throws<InvalidOperationException>();

        var followup = first with { TaskId = Guid.NewGuid(), PreviousId = first.TaskId };
        _ = other.Link.StartTask(followup);
        await other.ReachAsync(followup.TaskId, RunPhase.Completed);
        await Assert.That(await HostCalls.MemoryAsync(other.Link, followup.TaskId, StatusValue, string.Empty, timeout.Token)).Contains(EmptyStore);
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, first.TaskId, RecallValue, Panels, timeout.Token)).Contains(PanelFact);

        await node.RestartAsync();
        await using var reconnected = new TestMaster(node.Endpoint);
        await reconnected.ReadyAsync();
        var restored = await HostCalls.MemoryAsync(reconnected.Link, first.TaskId, StatusValue, string.Empty, timeout.Token);
        await Assert.That(restored).Contains(LastRecall).And.DoesNotContain(PanelFact);
        await Assert.That(await HostCalls.MemoryAsync(reconnected.Link, first.TaskId, RecallValue, Panels, timeout.Token)).Contains(PanelFact);
        await using var otherAgain = new TestMaster(node.Endpoint with { Token = token });
        await otherAgain.ReadyAsync();
        await Assert.That(() => HostCalls.MemoryAsync(otherAgain.Link, first.TaskId, ClearValue, ClearValue, timeout.Token)).Throws<InvalidOperationException>();
    }

    /// <summary>An authenticated Master cannot invent a scope or opt an existing conversation into memory.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DisabledAndUnknownConversationsRejectMemoryCalls()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(DeadlineSeconds));
        await using var grid = await TestGrid.StartAsync("Local master", "Remote leader");
        var owner = grid.Masters[1];
        var request = grid.Create("Describe the project.", [1], []);
        _ = owner.Link.StartTask(request);
        await owner.ReachAsync(request.TaskId, RunPhase.Completed);
        await Assert.That(() => HostCalls.MemoryAsync(owner.Link, request.TaskId, StatusValue, string.Empty, timeout.Token)).Throws<InvalidOperationException>();
        await Assert.That(() => HostCalls.MemoryAsync(owner.Link, Guid.NewGuid(), StatusValue, string.Empty, timeout.Token)).Throws<InvalidOperationException>();
        await Assert.That(() => HostCalls.MemoryAsync(grid.Masters[0].Link, request.TaskId, StatusValue, string.Empty, timeout.Token)).Throws<InvalidOperationException>();
    }

    /// <summary>The owner can activate local memory and later approve hosted recall without replacing the store.</summary>
    /// <returns>The active task checks.</returns>
    [Test]
    internal async Task OwnerEnablesMemoryDuringWork()
    {
        await using var grid = await TestGrid.StartAsync(PrimaryHost, "Standby");
        var node = grid.Nodes[0];
        node.Driver.IsStuck = true;
        var owner = grid.Masters[0];
        var request = grid.Create("Monitor panels.", [0, 1], []);
        var id = request.TaskId;
        _ = owner.Link.StartTask(request);
        await Wait.UntilAsync(() => !node.Driver.Requests.IsEmpty);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(LiveSeconds));
        var token = deadline.Token;
        const string local = HostCalls.EnableLocalMemory;
        const string cloud = HostCalls.EnableCloudMemory;
        var otherToken = Secrets.CreateToken();
        node.Store.SaveMasters([new("Other", Secrets.Hash(otherToken), DateTimeOffset.UnixEpoch)]);
        await using var other = new TestMaster(node.Endpoint with { Token = otherToken });
        await other.ReadyAsync();
        await Assert.That(() => HostCalls.MemoryAsync(other.Link, id, local, local, token)).Throws<InvalidOperationException>();
        await Assert.That(() => HostCalls.MemoryAsync(owner.Link, id, cloud, cloud, token)).Throws<InvalidOperationException>();
        await Assert.That(() => HostCalls.MemoryAsync(owner.Link, id, local, string.Empty, token)).Throws<InvalidOperationException>();
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, id, local, local, token)).Contains("cloud export off");
        _ = await HostCalls.MemoryAsync(owner.Link, id, Remember, PanelFact, token);
        var stored = node.Store.ReadCheckpoint(id);
        await Assert.That(stored.Request.SharedMemory).IsTrue();
        await Assert.That(stored.Request.AllowCloudMemory).IsFalse();
        await Assert.That(() => HostCalls.MemoryAsync(other.Link, id, cloud, cloud, token)).Throws<InvalidOperationException>();
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, id, cloud, cloud, token)).Contains("cloud export allowed");
        await Assert.That(node.Store.ReadCheckpoint(id).MemoryId).IsEqualTo(stored.MemoryId);
        await Assert.That(node.Store.ReadCheckpoint(id).Request.AllowCloudMemory).IsTrue();
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, id, RecallValue, Panels, token)).Contains(PanelFact);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
        owner.Link.CancelRun(id);
        await owner.ReachAsync(id, RunPhase.Cancelled);
    }

    /// <summary>The selected remote leader retains isolated memory across host restarts and confirmed clearing.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RemoteLeaderMemorySurvivesRestartAndClearsOnlyItsConversation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(LiveSeconds));
        await using var grid = await TestGrid.StartAsync("Local master", "Remote leader");
        var owner = grid.Masters[1];
        var first = grid.Create(FakeDriver.PlanMark + """{"tasks":[{"id":"panels","node":"n1","prompt":"Describe the project panels."}]}""", [1], [0]) with { SharedMemory = true };
        var second = grid.Create("Describe another project.", [1], []) with { SharedMemory = true };
        var supplied = new MemoryBinding(Guid.NewGuid(), grid.Nodes[0].Settings.Id, 1, Guid.NewGuid());
        _ = owner.Link.StartTask(first with { MemoryBinding = supplied });
        await owner.ReachAsync(first.TaskId, RunPhase.Completed);
        var saved = grid.Nodes[1].Store.LoadTasks().Find(item => item.Request.TaskId == first.TaskId)!;
        await Assert.That(saved.Request.MemoryBinding).IsEqualTo(saved.Binding);
        await Assert.That(saved.Binding.Id).IsNotEqualTo(supplied.Id);
        await Assert.That(saved.Binding.Owner).IsEqualTo(grid.Nodes[1].Settings.Id);
        await Assert.That(Array.Exists(grid.Nodes[0].Driver.Requests.ToArray(), request => request.TaskId == first.TaskId && request.SharedMemory)).IsTrue();
        _ = owner.Link.StartTask(second);
        await owner.ReachAsync(second.TaskId, RunPhase.Completed);

        const string Fact = "The project observatory uses cobalt ceramic panels for its telescope enclosure.";
        const string OtherFact = "The project greenhouse uses amber glass panels for its botanical enclosure.";
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, first.TaskId, Remember, Fact, timeout.Token)).Contains("stored");
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, second.TaskId, Remember, OtherFact, timeout.Token)).Contains("stored");
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, first.TaskId, StatusValue, string.Empty, timeout.Token)).Contains("Stored records: 1");
        var refreshed = await HostCalls.MemoryAsync(owner.Link, first.TaskId, StatusValue, string.Empty, timeout.Token);
        await Assert.That(refreshed).Contains("Last successful operation: remember at").And.DoesNotContain(Fact);
        var recalled = await HostCalls.MemoryAsync(owner.Link, first.TaskId, RecallValue, "project enclosure panels", timeout.Token);
        await Assert.That(recalled).Contains(CobaltCeramic);
        await Assert.That(recalled).DoesNotContain("amber glass");

        var rejected = await HostCalls.MemoryAsync(owner.Link, first.TaskId, Remember, "password=synthetic", timeout.Token);
        await Assert.That(rejected).Contains("sensitive");
        await grid.Nodes[1].RestartAsync();
        await using var reconnected = new TestMaster(grid.Nodes[1].Endpoint);
        await reconnected.ReadyAsync();
        var prior = await HostCalls.MemoryAsync(reconnected.Link, first.TaskId, StatusValue, string.Empty, timeout.Token);
        await Assert.That(prior).Contains(LastRecall).And.DoesNotContain("synthetic");
        await Assert.That(await HostCalls.MemoryAsync(reconnected.Link, first.TaskId, RecallValue, Panels, timeout.Token)).Contains(CobaltCeramic);
        await Assert.That(() => HostCalls.MemoryAsync(reconnected.Link, first.TaskId, ClearValue, string.Empty, timeout.Token)).Throws<InvalidOperationException>();
        await Assert.That(await HostCalls.MemoryAsync(reconnected.Link, first.TaskId, RecallValue, Panels, timeout.Token)).Contains(CobaltCeramic);
        await Assert.That(await HostCalls.MemoryAsync(reconnected.Link, first.TaskId, ClearValue, ClearValue, timeout.Token)).Contains("verified empty");
        var cleared = await HostCalls.MemoryAsync(reconnected.Link, first.TaskId, StatusValue, string.Empty, timeout.Token);
        await Assert.That(cleared).Contains(EmptyStore).And.Contains("Last successful operation: clear at");
        await Assert.That(await HostCalls.MemoryAsync(reconnected.Link, second.TaskId, RecallValue, "greenhouse panels", timeout.Token)).Contains("amber glass");
    }

    /// <summary>CLI submissions with memory start a real orchestration, even with only one agent.</summary>
    /// <returns>The integration test.</returns>
    [Test]
    internal async Task CommandLineSubmissionHasAnAuthoritativeStore()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var id = Guid.NewGuid();
        var options = new TaskOptions(TaskOptions.Submit, id, master.Catalog[0].Id, node.Folder, PermissionLevel.ReadOnly) { SharedMemory = true };
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var output = new StringWriter();
        await Assert.That(await TaskAutomation.RunAsync(node.Endpoint, options, Panels, output, deadline.Token)).IsEqualTo(0);
        _ = master.Link.AttachRun(id, 0);
        await master.ReachAsync(id, RunPhase.Completed);
        await Assert.That(await MemoryCommand.RunAsync(node.Endpoint, id, StatusValue, string.Empty, output, deadline.Token)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("generation 0").And.Contains(LastRecall);
        await Assert.That(node.Driver.Requests.ToArray()[0].Instructions).Contains("Memory is read-only");
    }

    /// <summary>Contributions from one worker appear in the next worker's context and at the Master.</summary>
    /// <returns>The integration test.</returns>
    [Test]
    internal async Task WorkerContributionReachesSiblingAndMaster()
    {
        await using var grid = await TestGrid.StartAsync("Leader", "Writer", "Reader");
        const int reader = 2;
        const string plan = """{"tasks":[{"id":"write","node":"n1","prompt":"Record panels."},{"id":"read","node":"n2","after":["write"],"prompt":"Recall the observatory panels."}]}""";
        grid.Nodes[1].Driver.Respond = static request =>
        {
            if (request.Prompt.Contains("Memory request completed", StringComparison.Ordinal))
            {
                return "Recorded.";
            }

            var nonce = request.Instructions.Split("\"agentGridMemory\":\"")[1].Split('"')[0];
            return $$"""{"agentGridMemory":"{{nonce}}","operation":"remember","text":"{{PanelFact}}"}""";
        };
        var owner = grid.Masters[0];
        var request = grid.Create(FakeDriver.PlanMark + plan, [0], [1, reader]) with { SharedMemory = true };
        _ = owner.Link.StartTask(request);
        await owner.ReachAsync(request.TaskId, RunPhase.Completed);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var result = await HostCalls.MemoryAsync(owner.Link, request.TaskId, RecallValue, Panels, deadline.Token);
        await Assert.That(result).Contains(PanelFact);
        await Assert.That(Array.Exists(grid.Nodes[reader].Driver.Requests.ToArray(), static run => run.Instructions.Contains(PanelFact, StringComparison.Ordinal))).IsTrue();
        await Assert.That(owner.Observer.GetText(request.TaskId)).DoesNotContain("agentGridMemory");
    }

    /// <summary>A partition alone cannot promote a standby or expose a second store.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PartitionDoesNotPromoteStandby()
    {
        await using var grid = await TestGrid.StartAsync(PrimaryHost, "Standby");
        grid.Nodes[0].Driver.IsStuck = true;
        var request = grid.Create("Monitor panels", [0, 1], []) with { SharedMemory = true };
        var id = request.TaskId;
        var owner = grid.Masters[0];
        _ = owner.Link.StartTask(request);
        await Wait.UntilAsync(() => !grid.Nodes[0].Driver.Requests.IsEmpty);
        using var timeout = new CancellationTokenSource(Wait.Patience);
        _ = await HostCalls.MemoryAsync(owner.Link, id, Remember, PanelFact, timeout.Token);
        grid.Nodes[0].Relay.Cut();
        grid.Nodes[1].Relay.Cut();
        const int beyondTakeoverSeconds = 4;
        await Task.Delay(TimeSpan.FromSeconds(beyondTakeoverSeconds), timeout.Token);
        await Assert.That(grid.Nodes[1].Driver.Requests.IsEmpty).IsTrue();
        await Assert.That(() => HostCalls.MemoryAsync(grid.Masters[1].Link, id, StatusValue, string.Empty, timeout.Token)).Throws<InvalidOperationException>();
        grid.Nodes[0].Relay.Restore();
        grid.Nodes[1].Relay.Restore();
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, id, RecallValue, Panels, timeout.Token)).Contains(PanelFact);
        owner.Link.CancelRun(id);
        await owner.ReachAsync(id, RunPhase.Cancelled);
    }

    /// <summary>Neither an independent branch nor a project switch inherits the previous scope.</summary>
    /// <param name="branch">Whether to branch instead of changing projects.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task ConversationScopeChanges(bool branch)
    {
        await using var grid = await TestGrid.StartAsync(PrimaryHost);
        var owner = grid.Masters[0];
        var node = grid.Nodes[0];
        var first = grid.Create("Start", [0], []) with { SharedMemory = true };
        _ = owner.Link.StartTask(first);
        await owner.ReachAsync(first.TaskId, RunPhase.Completed);
        using var timeout = new CancellationTokenSource(Wait.Patience);
        _ = await HostCalls.MemoryAsync(owner.Link, first.TaskId, Remember, PanelFact, timeout.Token);
        var second = first with
        {
            TaskId = Guid.NewGuid(),
            PreviousId = first.TaskId,
            BranchSourceId = branch ? first.TaskId : Guid.Empty,
            Project = branch ? null : new(Guid.NewGuid(), "Other project", string.Empty, [new(node.Settings.Id, node.Folder)]),
        };
        _ = owner.Link.StartTask(second);
        await owner.ReachAsync(second.TaskId, RunPhase.Completed);
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, second.TaskId, StatusValue, string.Empty, timeout.Token)).Contains(EmptyStore);
        await Assert.That(await HostCalls.MemoryAsync(owner.Link, first.TaskId, RecallValue, Panels, timeout.Token)).Contains(PanelFact);
    }

    /// <summary>Checks that promotion transfers acknowledged writes and fences the old generation.</summary>
    /// <returns>The integration test.</returns>
    [Test]
    internal async Task SharedConversationFollowsPlannedHandover()
    {
        await using var grid = await TestGrid.StartAsync("Origin", "Successor");
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var first = grid.Create("Start the project.", [0, 1], []) with { SharedMemory = true };
        var origin = grid.Masters[0];
        _ = origin.Link.StartTask(first);
        await origin.ReachAsync(first.TaskId, RunPhase.Completed);
        _ = await HostCalls.MemoryAsync(origin.Link, first.TaskId, Remember, PanelFact, deadline.Token);
        grid.Nodes[0].Driver.Failure = RunFailure.UsageLimit;
        var next = grid.Create("Recall the observatory panels.", [0, 1], []) with { SharedMemory = true, PreviousId = first.TaskId };
        _ = origin.Link.StartTask(next);
        var successor = grid.Masters[1];
        await Wait.UntilAsync(() => Array.Exists(successor.Observer.Listed, run => run.RunId == next.TaskId));
        _ = successor.Link.AttachRun(next.TaskId, 0);
        await successor.ReachAsync(next.TaskId, RunPhase.Completed);
        var result = await HostCalls.MemoryAsync(successor.Link, next.TaskId, RecallValue, Panels, deadline.Token);
        await Assert.That(result).Contains(PanelFact);
        await Assert.That(() => HostCalls.MemoryAsync(origin.Link, first.TaskId, StatusValue, string.Empty, deadline.Token)).Throws<InvalidOperationException>();
    }
}
