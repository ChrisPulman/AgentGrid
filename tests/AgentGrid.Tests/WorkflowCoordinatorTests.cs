// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Workflows;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises durable workflow gates and child lifecycle transitions.</summary>
internal sealed class WorkflowCoordinatorTests
{
    /// <summary>Max ticks in the workflow scenarios.</summary>
    private const int MaxTicks = 30;

    /// <summary>Delay seconds in the workflow scenarios.</summary>
    private const int DelaySeconds = 30;

    /// <summary>Two children in the workflow scenarios.</summary>
    private const int TwoChildren = 2;

    /// <summary>Three children in the workflow scenarios.</summary>
    private const int ThreeChildren = 3;

    /// <summary>Invalid retries in the workflow scenarios.</summary>
    private const int InvalidRetries = 6;

    /// <summary>Running in the workflow scenarios.</summary>
    private const string Running = "Running";

    /// <summary>Retry in the workflow scenarios.</summary>
    private const string Retry = "retry";

    /// <summary>Cleanup in the workflow scenarios.</summary>
    private const string Cleanup = "cleanup";

    /// <summary>Invalid plans are rejected before a durable run or child is created.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task InvalidPlansAreRejected()
    {
        using var folder = new TestFolder();
        var host = new WorkflowHost();
        var workflow = new WorkflowCoordinator(folder.Path, host, new ManualTime());
        await Assert.That(() => workflow.Create("empty", [])).Throws<InvalidOperationException>();
        await Assert.That(() => workflow.Create("duplicate", [Step("same"), Step("same")])).Throws<InvalidOperationException>();
        await Assert.That(() => workflow.Create("delay", [Step("work") with { WaitSeconds = -1 }])).Throws<InvalidOperationException>();
        await Assert.That(() => workflow.Create(Retry, [Step("work") with { Retries = InvalidRetries }])).Throws<InvalidOperationException>();
        await Assert.That(() => workflow.Create(Cleanup, [Step(Cleanup) with { Cleanup = true }])).Throws<InvalidOperationException>();
        await Assert.That(() => workflow.Create("suffix", [Step("work"), Step(Cleanup) with { Cleanup = true }, Step("later")])).Throws<InvalidOperationException>();
        await Assert.That(workflow.Runs.Length).IsZero();
        await Assert.That(host.Started.Count).IsZero();
    }

    /// <summary>Restarts preserve each gate and a dispatched child is never replayed.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task GatesSurviveRestart()
    {
        using var folder = new TestFolder();
        var host = new WorkflowHost();
        var time = new ManualTime();
        var workflow = new WorkflowCoordinator(folder.Path, host, time);
        workflow.Create("release", [new("deploy", "publish", DelaySeconds, "ready", true, 0, false)]);
        var id = workflow.Runs[0].Id;
        workflow = new(folder.Path, host, time);
        Advance(workflow, id, "Waiting");
        var due = workflow.Runs[0].Due;
        workflow = new(folder.Path, host, time);
        workflow.Tick();
        await Assert.That(workflow.Runs[0].Due).IsEqualTo(due);
        await Assert.That(host.Started.Count).IsZero();
        time.Advance(TimeSpan.FromSeconds(DelaySeconds));
        Advance(workflow, id, "Signal");
        workflow = new(folder.Path, host, time);
        await Assert.That(() => workflow.Act(id, "signal", "wrong")).Throws<InvalidOperationException>();
        workflow.Act(id, "signal", "ready");
        Advance(workflow, id, "Approval");
        workflow = new(folder.Path, host, time);
        workflow.Tick();
        await Assert.That(host.Started.Count).IsZero();
        workflow.Act(id, "approve", string.Empty);
        Advance(workflow, id, Running);
        var child = workflow.Runs[0].ChildId;
        workflow = new(folder.Path, host, time);
        workflow.Tick();
        await Assert.That(host.Started.Count).IsEqualTo(1);
        await Assert.That(workflow.Runs[0].ChildId).IsEqualTo(child);
        host.Phases[child] = RunPhase.Completed;
        Advance(workflow, id, "Completed");
        workflow = new(folder.Path, host, time);
        workflow.Tick();
        await Assert.That(workflow.Runs[0].Phase).IsEqualTo("Completed");
        await Assert.That(host.Started.Count).IsEqualTo(1);
    }

    /// <summary>Revoked scope blocks dispatch until an explicit resume revalidates it.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task PolicyBlocksAndResumes()
    {
        using var folder = new TestFolder();
        var host = new WorkflowHost();
        var time = new ManualTime();
        var workflow = new WorkflowCoordinator(folder.Path, host, time);
        workflow.Create("restricted", [Step("work")]);
        var id = workflow.Runs[0].Id;
        host.Error = "project access revoked";
        Advance(workflow, id, "Blocked");
        workflow = new(folder.Path, host, time);
        workflow.Tick();
        await Assert.That(host.Started.Count).IsZero();
        host.Error = string.Empty;
        workflow.Act(id, "resume", string.Empty);
        Advance(workflow, id, Running);
        await Assert.That(host.Started.Count).IsEqualTo(1);
    }

    /// <summary>Only confirmed failures retry, and exhausted attempts require a manual retry.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task RetriesAreBoundedAndDurable()
    {
        using var folder = new TestFolder();
        var host = new WorkflowHost();
        var time = new ManualTime();
        var workflow = new WorkflowCoordinator(folder.Path, host, time);
        workflow.Create(Retry, [Step("work") with { Retries = 1 }]);
        var id = workflow.Runs[0].Id;
        Advance(workflow, id, Running);
        var first = workflow.Runs[0].ChildId;
        _ = host.Phases.Remove(first);
        workflow = new(folder.Path, host, time);
        workflow.Tick();
        await Assert.That(host.Started.Count).IsEqualTo(1);
        host.Phases[first] = RunPhase.Failed;
        for (var tick = 0; tick < MaxTicks && host.Started.Count < TwoChildren; tick++)
        {
            workflow.Tick();
        }

        await Assert.That(host.Started.Count).IsEqualTo(TwoChildren);
        var second = host.Started[1].TaskId;
        await Assert.That(second).IsNotEqualTo(first);
        host.Phases[second] = RunPhase.Failed;
        Advance(workflow, id, "Failed");
        workflow = new(folder.Path, host, time);
        workflow.Tick();
        await Assert.That(host.Started.Count).IsEqualTo(TwoChildren);
        workflow.Act(id, Retry, string.Empty);
        Advance(workflow, id, Running);
        await Assert.That(host.Started.Count).IsEqualTo(ThreeChildren);
    }

    /// <summary>Cancellation waits for the child before dispatching cleanup.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task CancellationRunsCleanupAfterChildStops()
    {
        using var folder = new TestFolder();
        var host = new WorkflowHost();
        var time = new ManualTime();
        var workflow = new WorkflowCoordinator(folder.Path, host, time);
        workflow.Create("cancel", [Step("work"), Step(Cleanup) with { Cleanup = true }]);
        var id = workflow.Runs[0].Id;
        Advance(workflow, id, Running);
        var child = workflow.Runs[0].ChildId;
        workflow.Act(id, "cancel", string.Empty);
        workflow = new(folder.Path, host, time);
        workflow.Tick();
        await Assert.That(host.Started.Count).IsEqualTo(1);
        await Assert.That(host.Cancelled.Contains(child)).IsTrue();
        host.Phases[child] = RunPhase.Cancelled;
        for (var tick = 0; tick < MaxTicks && host.Started.Count < TwoChildren; tick++)
        {
            workflow.Tick();
        }

        await Assert.That(host.Started.Count).IsEqualTo(TwoChildren);
        await Assert.That(host.Started[1].Prompt).IsEqualTo(Cleanup);
        host.Phases[host.Started[1].TaskId] = RunPhase.Completed;
        Advance(workflow, id, "Cancelled");
        workflow = new(folder.Path, host, time);
        workflow.Tick();
        await Assert.That(host.Started.Count).IsEqualTo(TwoChildren);
    }

    /// <summary>A declined gate skips ordinary work but still runs cleanup.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task DeclineRunsOnlyCleanup()
    {
        using var folder = new TestFolder();
        var host = new WorkflowHost();
        var workflow = new WorkflowCoordinator(folder.Path, host, new ManualTime());
        workflow.Create("decline", [Step("work") with { Approval = true }, Step(Cleanup) with { Cleanup = true }]);
        var id = workflow.Runs[0].Id;
        Advance(workflow, id, "Approval");
        workflow.Act(id, "decline", string.Empty);
        Advance(workflow, id, Running);
        await Assert.That(host.Started[0].Prompt).IsEqualTo(Cleanup);
        host.Phases[host.Started[0].TaskId] = RunPhase.Completed;
        Advance(workflow, id, "Declined");
        await Assert.That(host.Started.Count).IsEqualTo(1);
    }

    /// <summary>The two-child limit spans all workflows, including recovered ones.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task ConcurrencyIsSharedAcrossRuns()
    {
        using var folder = new TestFolder();
        var host = new WorkflowHost();
        var time = new ManualTime();
        var workflow = new WorkflowCoordinator(folder.Path, host, time);
        workflow.Create("first", [Step("first")]);
        workflow.Create("second", [Step("second")]);
        workflow.Create("third", [Step("third")]);
        for (var tick = 0; tick < MaxTicks; tick++)
        {
            workflow.Tick();
        }

        await Assert.That(host.Started.Count).IsEqualTo(TwoChildren);
        workflow = new(folder.Path, host, time);
        workflow.Tick();
        await Assert.That(host.Started.Count).IsEqualTo(TwoChildren);
        host.Phases[host.Started[0].TaskId] = RunPhase.Completed;
        for (var tick = 0; tick < MaxTicks && host.Started.Count < ThreeChildren; tick++)
        {
            workflow.Tick();
        }

        await Assert.That(host.Started.Count).IsEqualTo(ThreeChildren);
        await Assert.That(new HashSet<Guid>(host.Started.ConvertAll(static request => request.TaskId)).Count).IsEqualTo(ThreeChildren);
    }

    /// <summary>A competing Master must lose its write before submitting a second child.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task StaleMasterCannotDispatch()
    {
        using var folder = new TestFolder();
        var host = new WorkflowHost();
        var clock = new ManualTime();
        var owner = new WorkflowCoordinator(folder.Path, host, clock);
        owner.Create("Build", [Step("Compile")]);
        var stale = new WorkflowCoordinator(folder.Path, host, clock);
        owner.Tick();
        await Assert.That(stale.Tick).Throws<IOException>();
        await Assert.That(host.Started.Count).IsEqualTo(1);
        var path = Path.Combine(folder.Path, "workflows.json");
        await File.WriteAllTextAsync(path, "{");
        await Assert.That(() => new WorkflowCoordinator(folder.Path, host, clock)).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo("{");
    }

    /// <summary>Unconfirmed dispatches require independent verification and explicit retry.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task ReconcileMissingChild()
    {
        using var folder = new TestFolder();
        var host = new WorkflowHost();
        var clock = new ManualTime();
        var workflow = new WorkflowCoordinator(folder.Path, host, clock);
        workflow.Create("Release", [Step("Publish")]);
        workflow.Tick();
        var id = workflow.Runs[0].Id;
        host.Phases.Clear();
        clock.Advance(TimeSpan.FromMinutes(1));
        workflow.Tick();
        workflow = new(folder.Path, host, clock);
        await Assert.That(workflow.Runs[0].Phase).IsEqualTo("Unconfirmed");
        await Assert.That(() => workflow.Act(id, Retry, string.Empty)).Throws<InvalidOperationException>();
        host.Phases[workflow.Runs[0].ChildId] = RunPhase.Running;
        await Assert.That(() => workflow.Act(id, "absent", string.Empty)).Throws<InvalidOperationException>();
        host.Phases.Clear();
        workflow.Act(id, "absent", string.Empty);
        workflow.Tick();
        await Assert.That(host.Started.Count).IsEqualTo(1);
        workflow.Act(id, Retry, string.Empty);
        workflow.Tick();
        await Assert.That(host.Started.Count).IsEqualTo(TwoChildren);
    }

    /// <summary>Creates an ungated step.</summary>
    /// <param name="prompt">Child prompt.</param>
    /// <returns>The step.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static WorkflowStep Step(string prompt) => new(prompt, prompt, 0, string.Empty, false, 0, false);

    /// <summary>Advances a bounded number of transitions to the requested phase.</summary>
    /// <param name="workflow">Coordinator.</param>
    /// <param name="id">Workflow identifier.</param>
    /// <param name="phase">Expected phase.</param>
    /// <exception cref="InvalidOperationException">The expected phase was never reached.</exception>
    private static void Advance(WorkflowCoordinator workflow, Guid id, string phase)
    {
        for (var tick = 0; tick < MaxTicks; tick++)
        {
            if (Array.Find(workflow.Runs, run => run.Id == id)!.Phase == phase)
            {
                return;
            }

            workflow.Tick();
        }

        throw new InvalidOperationException($"Workflow did not reach {phase}; reached {Array.Find(workflow.Runs, run => run.Id == id)!.Phase}.");
    }

    /// <summary>Records dispatches and exposes controlled child observations.</summary>
    private sealed class WorkflowHost : IWorkflowHost
    {
        /// <summary>Gets dispatched requests.</summary>
        internal List<TaskRequest> Started { get; } = [];

        /// <summary>Gets cancellation requests.</summary>
        internal HashSet<Guid> Cancelled { get; } = [];

        /// <summary>Gets the current observations.</summary>
        internal Dictionary<Guid, RunPhase> Phases { get; } = [];

        /// <summary>Gets or sets the current policy refusal.</summary>
        internal string Error { get; set; } = string.Empty;

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public TaskRequest Capture(string prompt) => new(Guid.NewGuid(), prompt, [], [], string.Empty, string.Empty);

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public string Validate(TaskRequest template) => Error;

        /// <inheritdoc/>
        public bool StartChild(TaskRequest request)
        {
            Started.Add(request);
            Phases[request.TaskId] = RunPhase.Running;
            return true;
        }

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public WorkflowObservation Observe(TaskRequest request) => new(Phases.TryGetValue(request.TaskId, out var phase) ? phase : null, string.Empty);

        /// <inheritdoc/>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        public void CancelChild(TaskRequest request) => Cancelled.Add(request.TaskId);

        /// <inheritdoc/>
        public void OpenChild(Guid taskId)
        {
        }
    }
}
