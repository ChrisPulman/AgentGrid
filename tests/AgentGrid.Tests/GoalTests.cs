// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests that the grid works on a goal until it is reached.</summary>
internal sealed class GoalTests
{
    /// <summary>The first host leads.</summary>
    private static readonly int[] _first = [0];

    /// <summary>The orchestrator goes on by itself, asks what only the user can decide, and stops when the goal is reached.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task GoalIsPursued()
    {
        await using var grid = await TestGrid.StartAsync("North");
        var (master, driver) = (grid.Masters[0], grid.Nodes[0].Driver);
        string[] answers = ["A part is done.", "Goal blocked: Which color?", "It is blue now.\n\n**Goal reached**"];
        foreach (var answer in answers)
        {
            driver.Answers.Enqueue(answer);
        }

        var request = grid.Create("Paint it", _first, []) with { IsGoal = true };
        _ = master.Link.StartTask(request);
        await Wait.UntilAsync(() => master.Observer.Approval > 0);
        await Assert.That(master.Observer.Question!.Questions[0].Text).IsEqualTo("Which color?");
        master.Link.ResolveApproval(request.TaskId, master.Observer.Approval, new(IsAllowed: true, ["Blue"]));
        await master.ReachAsync(request.TaskId, RunPhase.Completed);

        RunRequest[] turns = [.. driver.Requests];
        await Assert.That(turns.Length).IsEqualTo(answers.Length);
        await Assert.That(turns[0].Instructions).Contains(GoalReport.Reached);
        await Assert.That(turns[1].Prompt).Contains("not reported as reached");
        await Assert.That(turns[^1].Prompt).Contains("The user answers: Blue");
    }

    /// <summary>Only a line of its own reports the goal.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="isReached">Whether it reports the goal.</param>
    /// <param name="question">What it asks the user.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("Goal reached", true, "")]
    [Arguments("Done.\r\nGoal reached.\r\n", true, "")]
    [Arguments("## Goal reached\nIt works.", true, "")]
    [Arguments("The goal reached half of it.", false, "")]
    [Arguments("Goal reached only in part", false, "")]
    [Arguments("Goal blocked: Which one?\n\nGoal reached", true, "")]
    [Arguments("Hello\n**Goal blocked:** Which one?", false, "Which one?")]
    [Arguments("", false, "")]
    internal async Task ReportIsRead(string answer, bool isReached, string question)
    {
        await Assert.That(GoalReport.IsReached(answer, out var asked)).IsEqualTo(isReached);
        await Assert.That(asked).IsEqualTo(question);
    }
}
