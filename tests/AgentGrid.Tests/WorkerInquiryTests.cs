// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Runs;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises leader clarification and the original user form across live node links.</summary>
internal sealed class WorkerInquiryTests
{
    /// <summary>A delegated question with answers in the task context.</summary>
    private const string TaskText = "Use Blue, Small and Large. The name is Grid.\n" + FakeDriver.PlanMark + """{"tasks":[{"id":"check","node":"n1","prompt":"know"}]}""";

    /// <summary>Distinguishes the consultation from planning and final synthesis.</summary>
    private const string Marker = "Worker clarification.";

    /// <summary>The leader answers the worker through the existing approval transport.</summary>
    /// <param name="worker">The leader's own host or a peer.</param>
    /// <returns>The integration check.</returns>
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    internal async Task AnswersFromTask(int worker)
    {
        await using var grid = await TestGrid.StartAsync("Leader", "Worker");
        grid.Nodes[0].Driver.Respond = static request => request.Prompt.StartsWith(Marker, StringComparison.Ordinal) ? "Blue\nSmall, Large\nGrid" : null;
        var master = grid.Masters[0];
        var task = grid.Start(TaskText, [0], [worker]);
        await Wait.UntilAsync(() => master.Observer.Approvals > 0 || master.Observer.GetPhase(task) == RunPhase.Completed);
        await Assert.That(master.Observer.Approvals).IsEqualTo(0);
        await Assert.That(master.Observer.GetText(task, 1)).IsEqualTo("Blue;Small, Large;Grid");
        var checks = Array.FindAll(grid.Nodes[0].Driver.Requests.ToArray(), static request => request.Prompt.StartsWith(Marker, StringComparison.Ordinal));
        await Assert.That(checks).HasSingleItem();
        await Assert.That(checks[0].Permission).IsEqualTo(PermissionLevel.ReadOnly);
        await Assert.That(checks[0].SessionId).IsEmpty();
    }

    /// <summary>An unsupported answer escalates once with all original options.</summary>
    /// <returns>The integration check.</returns>
    [Test]
    internal async Task UnresolvedReturnsToUser()
    {
        await using var grid = await TestGrid.StartAsync("Leader", "Worker");
        grid.Nodes[0].Driver.Respond = static request => request.Prompt.StartsWith(Marker, StringComparison.Ordinal) ? "Red\nLarge\nInvented" : null;
        var master = grid.Masters[0];
        var task = grid.Start(TaskText, [0], [1]);
        await Wait.UntilAsync(() => master.Observer.Approval > 0);
        await Assert.That(master.Observer.Question!.Questions.Length).IsEqualTo(FakeDriver.Questions.Length);
        master.Link.ResolveApproval(task, master.Observer.Approval, new(true, ["Red", "Small", "User choice"]));
        await master.ReachAsync(task, RunPhase.Completed);
        await Assert.That(master.Observer.Approvals).IsEqualTo(1);
        await Assert.That(master.Observer.GetText(task, 1)).IsEqualTo("Red;Small;User choice");
    }

    /// <summary>Ending a worker withdraws a consultation and prevents a late reply.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task WorkerEnds()
    {
        using var log = new RunLog(Guid.NewGuid());
        var request = new RunRequest(Guid.NewGuid(), "id", "Agent", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty, TaskText, string.Empty, Guid.Empty, 0);
        using var run = new RemoteRun(request, log, 1, TimeProvider.System) { IsWorker = true };
        var pending = run.AskAsync(1, new(new("Question", string.Empty), FakeDriver.Questions) { IsClarification = true });
        var inquiry = run.Inquiry!;
        run.OnPhase(new(RunPhase.Cancelled));
        await Assert.That(inquiry.Complete(new RunAnswer(true, ["late"]))).IsFalse();
        await Assert.That((await pending).IsAllowed).IsFalse();
        await Assert.That(run.Inquiry).IsNull();
    }

    /// <summary>A fragment inside an unrelated word is not a grounded choice.</summary>
    /// <returns>The check.</returns>
    [Test]
    internal async Task PartialMatchesEscalate()
    {
        var inquiry = new WorkerInquiry(1, [FakeDriver.Questions[0]]);
        await Assert.That(inquiry.Validate("Configured", "Red")).IsNull();
        await Assert.That(inquiry.Validate("Use Red.", "Red")).IsNotNull();
        await Assert.That(inquiry.Validate("Use Red.", "ESCALATE")).IsNull();
    }

    /// <summary>Permission and sensitive requests never enter the context lookup.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task PermissionRequiresUser()
    {
        var activity = new RunActivity("Question", string.Empty);
        await Assert.That(WorkerInquiry.CanConsult(new(activity, []) { IsClarification = true })).IsFalse();
        await Assert.That(WorkerInquiry.CanConsult(new(activity, FakeDriver.Questions))).IsFalse();
        await Assert.That(WorkerInquiry.CanConsult(new(activity, FakeDriver.Questions) { IsClarification = true })).IsTrue();
        await Assert.That(WorkerInquiry.CanConsult(new(activity, [new("Access", "Which password?", false, [])]) { IsClarification = true })).IsFalse();
        await Assert.That(WorkerInquiry.CanConsult(new(new("Command", "write"), FakeDriver.Questions))).IsFalse();
    }
}
