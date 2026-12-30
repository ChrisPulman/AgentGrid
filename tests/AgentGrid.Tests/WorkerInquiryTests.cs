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
    /// <summary>The provider's structured information request.</summary>
    private const string QuestionTitle = "Question";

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

    /// <summary>The worker deadline remains active while a leader is checking a question.</summary>
    /// <returns>The integration check.</returns>
    [Test]
    internal async Task DisconnectDuringClarification()
    {
        const int DeadlineSeconds = 25;
        await using var grid = await TestGrid.StartAsync("Planner", "Peer");
        var leader = grid.Nodes[0].Driver;
        leader.Respond = _ =>
        {
            leader.IsStuck = true;
            return null;
        };
        var observer = grid.Masters[0].Observer;
        var task = grid.Start(TaskText, [0], [1]);
        await Wait.UntilAsync(() => Array.Exists(leader.Requests.ToArray(), static request => request.Prompt.StartsWith(Marker, StringComparison.Ordinal)));
        leader.IsStuck = false;
        leader.Respond = null;
        grid.Nodes[1].Relay.Cut();
        await Wait.UntilAsync(() => observer.GetFailure(task, 1) == RunFailure.Unreachable, TimeSpan.FromSeconds(DeadlineSeconds));
        await Wait.UntilAsync(() => !leader.CancelledTurns.IsEmpty);
        await Assert.That(observer.Approvals).IsEqualTo(0);
    }

    /// <summary>Ending a worker withdraws a consultation and prevents a late reply.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task WorkerEnds()
    {
        using var log = new RunLog(Guid.NewGuid());
        var request = new RunRequest(Guid.NewGuid(), "id", "Agent", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty, TaskText, string.Empty, Guid.Empty, 0);
        using var run = new RemoteRun(request, log, 1, TimeProvider.System) { IsWorker = true };
        var pending = run.AskAsync(1, new(new(QuestionTitle, string.Empty), FakeDriver.Questions) { IsClarification = true });
        var inquiry = run.Inquiry!;
        run.OnPhase(new(RunPhase.Cancelled));
        await Assert.That(inquiry.Complete(new RunAnswer(true, ["late"]))).IsFalse();
        await Assert.That((await pending).IsAllowed).IsFalse();
        await Assert.That(run.Inquiry).IsNull();
    }

    /// <summary>Concurrent clarification requests stay separate and are processed in arrival order.</summary>
    /// <returns>The checks.</returns>
    [Test]
    internal async Task ConcurrentRequests()
    {
        using var log = new RunLog(Guid.NewGuid());
        var request = new RunRequest(Guid.NewGuid(), "id", "Agent", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty, TaskText, string.Empty, Guid.Empty, 0);
        using var run = new RemoteRun(request, log, 1, TimeProvider.System) { IsWorker = true };
        var question = new RunQuestion(new(QuestionTitle, string.Empty), FakeDriver.Questions) { IsClarification = true };
        var first = run.AskAsync(1, question);
        const int Second = 2;
        var second = run.AskAsync(Second, question);
        await Assert.That(log.FindQuestions([])).IsFalse();
        var current = run.Inquiry!;
        await Assert.That(current.Number).IsEqualTo(1);
        run.OnApprovalResolved(1, RunAnswer.Declined);
        await Assert.That((await first).IsAllowed).IsFalse();
        await Assert.That(current.Complete(new RunAnswer(true, ["stale"]))).IsFalse();
        await Assert.That(run.Inquiry!.Number).IsEqualTo(Second);
        await Assert.That(run.Inquiry!.Complete(new RunAnswer(true, ["Blue"]))).IsTrue();
        await Assert.That((await second).GetText(0)).IsEqualTo("Blue");
        await Assert.That(run.Inquiry).IsNull();
    }

    /// <summary>A mentioned alternative is not a user decision.</summary>
    /// <param name="context">An ambiguous or unrelated occurrence.</param>
    /// <returns>The check.</returns>
    [Test]
    [Arguments("Do not use Red.")]
    [Arguments("Use Red?")]
    [Arguments("Use Red or Blue.")]
    [Arguments("Use Red-Blue.")]
    [Arguments("Use Red_Blue.")]
    [Arguments("Use Red. Actually use Blue.")]
    internal async Task AmbiguousChoices(string context)
    {
        var inquiry = new WorkerInquiry(1, [FakeDriver.Questions[0]]);
        await Assert.That(inquiry.Validate(context, "Red")).IsNull();
    }

    /// <summary>Free text must relate to the requested field.</summary>
    /// <returns>The check.</returns>
    [Test]
    internal async Task UnrelatedField()
    {
        var inquiry = new WorkerInquiry(1, [FakeDriver.Questions[^1]]);
        await Assert.That(inquiry.Validate("Use Blue. The name is Grid.", "Blue")).IsNull();
        await Assert.That(inquiry.Validate("Use Blue. The name is Grid.", "Grid")).IsNotNull();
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
        var activity = new RunActivity(QuestionTitle, string.Empty);
        await Assert.That(WorkerInquiry.CanConsult(new(activity, []) { IsClarification = true })).IsFalse();
        await Assert.That(WorkerInquiry.CanConsult(new(activity, FakeDriver.Questions))).IsFalse();
        await Assert.That(WorkerInquiry.CanConsult(new(activity, FakeDriver.Questions) { IsClarification = true })).IsTrue();
        await Assert.That(WorkerInquiry.CanConsult(new(activity, [new("Access", "Which password?", false, [])]) { IsClarification = true })).IsFalse();
        await Assert.That(WorkerInquiry.CanConsult(new(new("Command", "write"), FakeDriver.Questions))).IsFalse();
    }
}
