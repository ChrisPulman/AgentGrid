// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises concurrent project tasks through one authenticated orchestrator.</summary>
internal sealed class ParallelProjectTests
{
    /// <summary>The first task's distinct output file.</summary>
    private const string FirstFile = "parallel-first.txt";

    /// <summary>The second task's distinct output file.</summary>
    private const string SecondFile = "parallel-second.txt";

    /// <summary>The user's staged work.</summary>
    private const string StagedFile = "staged.txt";

    /// <summary>A plan whose worker requires a decision.</summary>
    private const string ApprovalPlan = FakeDriver.PlanMark + """{"tasks":[{"id":"decision","node":"me","prompt":"ask"}]}""";

    /// <summary>Allows both leaders and their workers to overlap.</summary>
    private static readonly NodeLimits _limits = new(4, 100, 0, 1, PermissionLevel.AutoEdit);

    /// <summary>Both tasks use the same leader.</summary>
    private static readonly int[] _leader = [0];

    /// <summary>Concurrent workers preserve each project's user edits, index and commit.</summary>
    /// <param name="sameProject">Whether both tasks share the exact project identity.</param>
    /// <returns>The network and repository checks.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task ConcurrentWritesPreserveProjectState(bool sameProject)
    {
        const int writers = 2;
        const string revision = "rev-parse";
        using var first = await TestRepository.CreateAsync();
        using var second = await TestRepository.CreateAsync();
        await using var grid = await TestGrid.StartAsync("Parallel");
        var master = grid.Masters[0];
        master.Link.SetLimits(_limits);
        await Wait.UntilAsync(() => master.Limits == _limits);
        first.Write(StagedFile, "user staged\n");
        first.Write(TestRepository.FileName, "user unstaged\n");
        _ = await first.GitAsync("add", StagedFile);
        var head = await first.GitAsync(revision, "HEAD");
        var index = await first.GitAsync("diff", "--cached");
        var otherHead = await second.GitAsync(revision, "HEAD");
        var project = Project(grid, first);
        var otherProject = sameProject ? project : Project(grid, second);
        var arrived = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        grid.Nodes[0].Driver.BeforeWrite = () =>
        {
            if (Interlocked.Increment(ref arrived) == writers)
            {
                _ = release.TrySetResult();
            }

            return release.Task;
        };
        var firstTask = grid.Create(WritePlan(FirstFile, "alpha"), _leader, _leader) with { Project = project };
        var secondTask = grid.Create(WritePlan(SecondFile, "beta"), _leader, _leader) with { Project = otherProject };
        _ = master.Link.StartTask(firstTask);
        _ = master.Link.StartTask(secondTask);
        try
        {
            // Neither write can finish until both provider turns are executing.
            await Wait.UntilAsync(() => Volatile.Read(ref arrived) == writers);
            await Task.WhenAll(master.ReachAsync(firstTask.TaskId, RunPhase.Completed), master.ReachAsync(secondTask.TaskId, RunPhase.Completed));
            await Assert.That(first.Read(FirstFile)).IsEqualTo("alpha\n");
            await Assert.That((sameProject ? first : second).Read(SecondFile)).IsEqualTo("beta\n");
            await Assert.That(master.Observer.GetText(firstTask.TaskId)).Contains(FirstFile).And.DoesNotContain(SecondFile);
            await Assert.That(master.Observer.GetText(secondTask.TaskId)).Contains(SecondFile).And.DoesNotContain(FirstFile);
            await Assert.That(first.Read(TestRepository.FileName)).IsEqualTo("user unstaged\n");
            await Assert.That(first.Read(StagedFile)).IsEqualTo("user staged\n");
            await Assert.That(await first.GitAsync(revision, "HEAD")).IsEqualTo(head);
            await Assert.That(await first.GitAsync("diff", "--cached")).IsEqualTo(index);
            await Assert.That(await second.GitAsync(revision, "HEAD")).IsEqualTo(otherHead);
            if (!sameProject)
            {
                await Assert.That(File.Exists(Path.Combine(first.Root, SecondFile))).IsFalse();
                await Assert.That(File.Exists(Path.Combine(second.Root, FirstFile))).IsFalse();
            }
        }
        finally
        {
            _ = release.TrySetResult();
        }
    }

    /// <summary>Deciding one task leaves the other task's pending approval intact.</summary>
    /// <param name="sameProject">Whether both tasks share the exact project identity.</param>
    /// <returns>The isolated approval and output checks.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task ConcurrentApprovalsRemainIndependent(bool sameProject)
    {
        using var first = await TestRepository.CreateAsync();
        using var second = await TestRepository.CreateAsync();
        await using var grid = await TestGrid.StartAsync("Parallel");
        var master = grid.Masters[0];
        const int decisions = 2;
        master.Link.SetLimits(_limits);
        await Wait.UntilAsync(() => master.Limits == _limits);
        var project = Project(grid, first);
        var firstTask = grid.Create(ApprovalPlan, _leader, _leader) with { Project = project };
        var secondTask = grid.Create(ApprovalPlan, _leader, _leader) with { Project = sameProject ? project : Project(grid, second) };
        _ = master.Link.StartTask(firstTask);
        await Wait.UntilAsync(() => master.Observer.Approval > 0);
        var firstApproval = master.Observer.Approval;
        _ = master.Link.StartTask(secondTask);
        await Wait.UntilAsync(() => master.Observer.Approvals == decisions && master.Observer.Approval != firstApproval);
        var secondApproval = master.Observer.Approval;
        master.Link.ResolveApproval(firstTask.TaskId, firstApproval, RunAnswer.Declined);
        await Wait.UntilAsync(() => master.Observer.GetPhase(firstTask.TaskId)?.IsFinished == true || master.Observer.Approvals > decisions);
        await Assert.That(master.Observer.Approvals).IsEqualTo(decisions);
        await Assert.That(master.Observer.GetPhase(firstTask.TaskId)).IsEqualTo(RunPhase.Completed);
        await Assert.That(master.Observer.GetText(firstTask.TaskId, 1)).IsEqualTo("denied[Project]");
        await Assert.That(master.Observer.GetPhase(secondTask.TaskId, 1)).IsEqualTo(RunPhase.AwaitingApproval);
        await Assert.That(master.Observer.GetPhase(secondTask.TaskId)).IsNotEqualTo(RunPhase.Completed);
        await Assert.That(master.Observer.GetText(secondTask.TaskId, 1)).IsEmpty();
        master.Link.ResolveApproval(secondTask.TaskId, secondApproval, new(IsAllowed: true, []));
        await master.ReachAsync(secondTask.TaskId, RunPhase.Completed);
        await Assert.That(master.Observer.GetText(secondTask.TaskId, 1)).IsEqualTo("allowed[Project]");
        await Assert.That(master.Observer.GetText(firstTask.TaskId, 1)).IsEqualTo("denied[Project]");
    }

    /// <summary>Identifies a repository on the shared orchestrator.</summary>
    /// <param name="grid">The authenticated grid.</param>
    /// <param name="repository">The source repository.</param>
    /// <returns>The selected project.</returns>
    private static ProjectInfo Project(TestGrid grid, TestRepository repository) => new(Guid.NewGuid(), "Parallel project", string.Empty, [new(grid.Nodes[0].Settings.Id, repository.Root)]);

    /// <summary>Builds a single independent file-writing assignment.</summary>
    /// <param name="file">The relative output file.</param>
    /// <param name="text">The distinct output text.</param>
    /// <returns>The scripted orchestrator prompt.</returns>
    private static string WritePlan(string file, string text) => FakeDriver.PlanMark + $$"""{"tasks":[{"id":"write","node":"me","prompt":"WRITE {{file}} {{text}}"}]}""";
}
