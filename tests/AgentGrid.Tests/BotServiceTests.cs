// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks fixed bot authority, isolated runs and persistent lifecycle decisions.</summary>
internal sealed class BotServiceTests
{
    /// <summary>The owner credential.</summary>
    private static readonly string _owner = Secrets.Hash(Secrets.CreateToken());

    /// <summary>An approved caller credential.</summary>
    private static readonly string _caller = Secrets.Hash(Secrets.CreateToken());

    /// <summary>A paired caller without a grant.</summary>
    private static readonly string _other = Secrets.Hash(Secrets.CreateToken());

    /// <summary>Callers can trigger the fixed definition but cannot inspect history or replace its scope.</summary>
    /// <returns>The authorization checks.</returns>
    [Test]
    internal async Task RestrictsInvocationsToApprovedCallers()
    {
        using var fixture = await Fixture.CreateAsync();
        var bot = await fixture.ApproveAsync();
        var hidden = await fixture.Service.ExecuteAsync(_other, new(BotAction.List, Guid.Empty), CancellationToken.None);
        await Assert.That(hidden.Cards).IsEmpty();
        await Assert.That(() => fixture.Service.ExecuteAsync(_other, new(BotAction.Run, bot.Id), CancellationToken.None)).Throws<InvalidOperationException>();
        var command = new BotCommand(BotAction.Run, bot.Id) { Definition = bot with { Prompt = "Unapproved task" } };
        await Assert.That(() => fixture.Service.ExecuteAsync(_caller, command, CancellationToken.None)).Throws<InvalidOperationException>();
        var reply = await fixture.Service.ExecuteAsync(_caller, new(BotAction.Run, bot.Id), CancellationToken.None);
        await Assert.That(reply.Cards).HasSingleItem();
        await Assert.That(reply.Cards[0].Definition).IsNull();
        await Assert.That(reply.Cards[0].Runs).IsEmpty();
        var started = fixture.Requests[0];
        await Assert.That(started.Prompt).IsEqualTo(bot.Prompt);
        await Assert.That(started.BotId).IsEqualTo(bot.Id);
        await Assert.That(started.Workers).IsEmpty();
        await Assert.That(started.Orchestrators).HasSingleItem();
        await Assert.That(started.Orchestrators[0].Instructions).IsEqualTo(bot.Persona);
        await Assert.That(started.SharedMemory).IsTrue();
        await Assert.That(started.AllowCloudMemory).IsFalse();
        await Assert.That(started.MemoryBinding).IsEqualTo(default(MemoryBinding));
        await Assert.That(fixture.Masters[0]).IsEqualTo(_owner);
    }

    /// <summary>Each finished invocation leaves its own committed checkout for human review.</summary>
    /// <returns>The workspace and history assertions.</returns>
    [Test]
    internal async Task SeparatesRunsAndPreservesHistory()
    {
        const int runCount = 2;
        using var fixture = await Fixture.CreateAsync();
        var bot = await fixture.ApproveAsync();
        await fixture.Service.ExecuteAsync(_owner, new(BotAction.Run, bot.Id), CancellationToken.None);
        var first = fixture.Requests[0];
        var path = first.Project!.FindFolder(fixture.Host);
        await Assert.That(path).IsNotEqualTo(fixture.Repository.Root);
        await File.WriteAllTextAsync(Path.Combine(path, TestRepository.FileName), "private bot change");
        fixture.Finish(first.TaskId);
        await fixture.Service.ExecuteAsync(_owner, new(BotAction.Run, bot.Id), CancellationToken.None);
        var second = fixture.Requests[1];
        var next = second.Project!.FindFolder(fixture.Host);
        await Assert.That(next).IsNotEqualTo(path);
        await Assert.That(second.TaskId).IsNotEqualTo(first.TaskId);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(next, TestRepository.FileName))).IsEqualTo(fixture.Repository.Read(TestRepository.FileName));
        var reply = await fixture.Service.ExecuteAsync(_owner, new(BotAction.List, Guid.Empty), CancellationToken.None);
        await Assert.That(reply.Cards[0].Runs.Length).IsEqualTo(runCount);
        await Assert.That(reply.Cards[0].Runs[1].Active).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(path, TestRepository.FileName))).IsEqualTo("private bot change");
    }

    /// <summary>Due recurrence starts once, waits for active work and is permanently removed on revocation.</summary>
    /// <param name="action">The owner's lifecycle decision.</param>
    /// <returns>The scheduling and cancellation checks.</returns>
    [Test]
    [Arguments(BotAction.Revoke)]
    [Arguments(BotAction.TakeOver)]
    internal async Task StopsActiveAndScheduledWork(BotAction action)
    {
        using var fixture = await Fixture.CreateAsync();
        var schedule = new ScheduledTask(Guid.NewGuid(), "ignored", ScheduleRepeat.Hourly, fixture.Clock.GetUtcNow().AddMinutes(1).UtcDateTime);
        var bot = await fixture.ApproveAsync(schedule);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        await fixture.Service.CheckAsync(CancellationToken.None);
        await fixture.Service.CheckAsync(CancellationToken.None);
        await Assert.That(fixture.Requests).HasSingleItem();
        await Assert.That(() => fixture.Service.ExecuteAsync(_owner, new(BotAction.Run, bot.Id), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(() => fixture.Service.ExecuteAsync(_caller, new(action, bot.Id), CancellationToken.None)).Throws<InvalidOperationException>();
        var reply = await fixture.Service.ExecuteAsync(_owner, new(action, bot.Id), CancellationToken.None);
        await Assert.That(reply.Cards[0].Revoked).IsTrue();
        await Assert.That(reply.Cards[0].Definition!.Schedule).IsNull();
        await Assert.That(reply.Cards[0].Definition!.Callers).IsEmpty();
        await Assert.That(fixture.Tasks[fixture.Requests[0].TaskId].Stopping.IsCancellationRequested).IsTrue();
        fixture.Clock.Advance(TimeSpan.FromHours(1));
        await fixture.Service.CheckAsync(CancellationToken.None);
        await Assert.That(fixture.Requests).HasSingleItem();
        await Assert.That(() => fixture.Service.ExecuteAsync(_caller, new(BotAction.Run, bot.Id), CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Current node ceilings and owner pairing remain authoritative after approval.</summary>
    /// <returns>The runtime revocation checks.</returns>
    [Test]
    internal async Task RechecksNodePermissionAndTrust()
    {
        using var fixture = await Fixture.CreateAsync();
        var bot = await fixture.ApproveAsync();
        fixture.Permission = PermissionLevel.ReadOnly;
        await Assert.That(() => fixture.Service.ExecuteAsync(_owner, new(BotAction.Run, bot.Id), CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(fixture.Requests).IsEmpty();
        fixture.Permission = PermissionLevel.AutoEdit;
        await fixture.Service.ExecuteAsync(_owner, new(BotAction.Run, bot.Id), CancellationToken.None);
        _ = fixture.Trusted.Remove(_owner);
        await fixture.Service.CheckAsync(CancellationToken.None);
        await Assert.That(fixture.Tasks[fixture.Requests[0].TaskId].Stopping.IsCancellationRequested).IsTrue();
        var reply = await fixture.Service.ExecuteAsync(_caller, new(BotAction.List, Guid.Empty), CancellationToken.None);
        await Assert.That(reply.Cards).IsEmpty();
    }

    /// <summary>A recurrence advances after completed work and consumes each occurrence once.</summary>
    /// <returns>The durable timer checks.</returns>
    [Test]
    internal async Task AdvancesRecurringSchedule()
    {
        const int occurrences = 2;
        using var fixture = await Fixture.CreateAsync();
        var first = fixture.Clock.GetUtcNow().AddMinutes(1);
        var schedule = new ScheduledTask(Guid.NewGuid(), "ignored", ScheduleRepeat.Hourly, first.UtcDateTime);
        _ = await fixture.ApproveAsync(schedule);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        await fixture.Service.CheckAsync(CancellationToken.None);
        fixture.Finish(fixture.Requests[0].TaskId);
        fixture.Clock.Advance(TimeSpan.FromHours(1));
        await fixture.Service.CheckAsync(CancellationToken.None);
        await fixture.Service.CheckAsync(CancellationToken.None);
        await Assert.That(fixture.Requests.Count).IsEqualTo(occurrences);
        var reply = await fixture.Service.ExecuteAsync(_owner, new(BotAction.List, Guid.Empty), CancellationToken.None);
        await Assert.That(reply.Cards[0].Definition!.Schedule!.Last).IsEqualTo(fixture.Clock.GetUtcNow());
        await Assert.That(reply.Cards[0].Definition!.Schedule!.Next!.Value).IsGreaterThan(fixture.Clock.GetUtcNow());
        await Assert.That(reply.Cards[0].Runs[0].TaskId).IsNotEqualTo(reply.Cards[0].Runs[1].TaskId);
    }

    /// <summary>A deterministic runtime around actual disposable Git worktrees.</summary>
    /// <param name="repository">Approved source checkout.</param>
    private sealed class Fixture(TestRepository repository) : IDisposable
    {
        /// <summary>The private registry directory.</summary>
        private readonly TestFolder _folder = new();

        /// <summary>Gets the host identity.</summary>
        internal Guid Host { get; } = Guid.NewGuid();

        /// <summary>Gets the approved checkout.</summary>
        internal TestRepository Repository { get; } = repository;

        /// <summary>Gets the deterministic clock.</summary>
        internal ManualTime Clock { get; } = new();

        /// <summary>Gets the currently paired Masters.</summary>
        internal HashSet<string> Trusted { get; } = [_owner, _caller, _other];

        /// <summary>Gets or sets the owner ceiling.</summary>
        internal PermissionLevel Permission { get; set; } = PermissionLevel.AutoEdit;

        /// <summary>Gets dispatched requests.</summary>
        internal List<TaskRequest> Requests { get; } = [];

        /// <summary>Gets the recorded task owners.</summary>
        internal List<string> Masters { get; } = [];

        /// <summary>Gets the active orchestrator tasks.</summary>
        internal Dictionary<Guid, ActiveTask> Tasks { get; } = [];

        /// <summary>Gets the bot service.</summary>
        internal BotService Service { get; private set; } = null!;

        /// <inheritdoc/>
        public void Dispose()
        {
            Service.Dispose();
            foreach (var task in Tasks.Values)
            {
                task.Dispose();
            }

            _folder.Dispose();
            Repository.Dispose();
        }

        /// <summary>Creates a runtime backed by one actual Git repository.</summary>
        /// <returns>The fixture.</returns>
        internal static async Task<Fixture> CreateAsync()
        {
            var fixture = new Fixture(await TestRepository.CreateAsync());
            var runtime = new BotRuntime(fixture.Host, fixture.Trusted.Contains, static _ => true, () => fixture.Permission, fixture.Start, fixture.Find, fixture.Clock);
            fixture.Service = new(fixture._folder.Path, runtime);
            return fixture;
        }

        /// <summary>Approves a fixed task and optional future recurrence.</summary>
        /// <param name="schedule">Optional timer.</param>
        /// <returns>The persisted bot.</returns>
        internal async Task<BotDefinition> ApproveAsync(ScheduledTask? schedule = null)
        {
            var project = new ProjectInfo(Guid.NewGuid(), "Source", string.Empty, [new(Host, Repository.Root)]);
            var agent = new NodeProfile(Host, "test-agent", "Test Agent", string.Empty, string.Empty, PermissionLevel.AutoEdit, string.Empty, string.Empty);
            var definition = new BotDefinition(Guid.Empty, "Build monitor", "Inspect the approved project", "Run project checks", project, agent, true, [BotPolicy.Caller(_caller)], schedule);
            var reply = await Service.ExecuteAsync(_owner, new(BotAction.Create, Guid.Empty) { Definition = definition }, CancellationToken.None);
            return reply.Cards[0].Definition!;
        }

        /// <summary>Marks the scripted provider task finished.</summary>
        /// <param name="id">Task identity.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Finish(Guid id) => Tasks[id].Work = Task.CompletedTask;

        /// <summary>Finds a retained task.</summary>
        /// <param name="id">Task identity.</param>
        /// <returns>The scripted run.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ActiveTask? Find(Guid id) => Tasks.GetValueOrDefault(id);

        /// <summary>Records a constrained dispatch and keeps it active until the test decides.</summary>
        /// <param name="request">Approved task.</param>
        /// <param name="master">Owner authority.</param>
        private void Start(TaskRequest request, string master)
        {
            Requests.Add(request);
            Masters.Add(master);
            Tasks.Add(request.TaskId, new(new() { Request = request, MemoryMaster = master }) { Work = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task });
        }
    }
}
