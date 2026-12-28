// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests that everything an orchestrator wants to know from the user becomes a card.</summary>
internal sealed class WrittenQuestionTests
{
    /// <summary>The name of the host.</summary>
    private const string Host = "North";

    /// <summary>What the user asks for.</summary>
    private const string Prompt = "Paint it";

    /// <summary>The nodes that lead.</summary>
    private static readonly int[] _first = [0];

    /// <summary>Questions in an answer become one card each, with what the agent suggests as the first option.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task QuestionsInTextAreFound()
    {
        const string Text = """
            The round is done.

            **Questions for you:**

            1. **D2:** should X9 to X14 be in scope? I suggest yes, with the Arrow C stream optional, because you asked for full parity. I won't start them until you answer.
            2. **D4:** is it acceptable that one transaction can't write to several attached databases?
               I suggest documenting it as a limit.

            I go on with the rest. Is that all?
            """;
        var questions = WrittenQuestions.Read(Text.ReplaceLineEndings("\n"));

        await Assert.That(Array.ConvertAll(questions, static item => item.Title)).IsEquivalentTo(["D2", "D4"]);
        await Assert.That(questions[0].Text).StartsWith("should X9 to X14 be in scope?");
        await Assert.That(questions[0].Options[0].Label).IsEqualTo(WrittenQuestions.Recommended);
        await Assert.That(questions[0].Options[0].Description).IsEqualTo("I suggest yes, with the Arrow C stream optional, because you asked for full parity.");
        await Assert.That(questions[1].Options[0].Description).IsEqualTo("I suggest documenting it as a limit.");
    }

    /// <summary>What an agent does unless the user objects is a decision for each name in it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ProposalsAreFound()
    {
        const string Text = "**Your decisions:** unless you object, I'll follow the proposals in `NodeTasks.md` for D1 (codecs and aggregate functions become public API) "
            + "and D3 (the shell stays in R14 as a separate project). They come up in the round after this one.";
        var questions = WrittenQuestions.Read(Text);

        await Assert.That(Array.ConvertAll(questions, static item => item.Title)).IsEquivalentTo(["D1", "D3"]);
        await Assert.That(questions[0].Options[0].Description).IsEqualTo("codecs and aggregate functions become public API");
        await Assert.That(questions[1].Text).Contains("the shell stays in R14 as a separate project");
    }

    /// <summary>Other text does not become a card, and short forms do.</summary>
    /// <param name="text">The text.</param>
    /// <param name="count">How many cards it makes.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("Why did it fail? The disk was full.\n- Is it fixed? Yes.", 0)]
    [Arguments("## Questions\nNone.", 0)]
    [Arguments("```\nunless you object\n```", 0)]
    [Arguments("", 0)]
    [Arguments("Unless you object, I'll delete the old tests.", 1)]
    [Arguments("Question for you: which color?", 1)]
    [Arguments("## Open questions\n- Red or blue?\n- Tests too?", 2)]
    internal async Task OnlyQuestionsAreFound(string text, int count) => await Assert.That(WrittenQuestions.Read(text).Length).IsEqualTo(count);

    /// <summary>A block of questions gives cards with the recommended option first.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BlockIsAsked()
    {
        const string Block = """
            Two things.
            ```agentgrid
            {"questions":[{"title":"Color","question":"Which color?","options":[{"label":"Red"},{"label":"Blue","description":"Calm","recommended":true}]},{"question":"Which name?"}]}
            ```
            """;
        await using var grid = await TestGrid.StartAsync(Host);
        var (master, driver) = (grid.Masters[0], grid.Nodes[0].Driver);
        driver.Answers.Enqueue(Block);
        driver.Answers.Enqueue("It is blue.");
        var request = grid.Create(Prompt, _first, []);
        _ = master.Link.StartTask(request);
        await Wait.UntilAsync(() => master.Observer.Approval > 0);
        var asked = master.Observer.Question!.Questions;
        await Assert.That(Array.ConvertAll(asked, static item => item.Text)).IsEquivalentTo(["Which color?", "Which name?"]);
        await Assert.That(asked[0].Options[0]).IsEqualTo(new("Blue", "Recommended. Calm"));
        master.Link.ResolveApproval(request.TaskId, master.Observer.Approval, new(IsAllowed: true, ["Blue", "Rex"]));
        await master.ReachAsync(request.TaskId, RunPhase.Completed);

        RunRequest[] turns = [.. driver.Requests];
        await Assert.That(turns[0].Instructions).Contains("\"questions\"");
        await Assert.That(turns[^1].Prompt).Contains("The user answers: Blue");
        await Assert.That(turns[^1].Prompt).Contains("The user answers: Rex");
    }

    /// <summary>A message to a task that waits for answers is the answer, and the orchestrator gets it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MessageIsAnAnswer()
    {
        await using var grid = await TestGrid.StartAsync(Host);
        var (master, driver) = (grid.Masters[0], grid.Nodes[0].Driver);
        driver.Answers.Enqueue("Questions:\n1. Which color?");
        driver.Answers.Enqueue("It is green.");
        var request = grid.Create(Prompt, _first, []);
        _ = master.Link.StartTask(request);
        await Wait.UntilAsync(() => master.Observer.Approval > 0);
        master.Link.Tell(request.TaskId, "Take green");
        await master.ReachAsync(request.TaskId, RunPhase.Completed);

        RunRequest[] turns = [.. driver.Requests];
        await Assert.That(turns[^1].Prompt).Contains("Take green");
    }

    /// <summary>A task does not go on when the user does not answer its last questions.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefusalEndsTheTask()
    {
        await using var grid = await TestGrid.StartAsync(Host);
        var (master, driver) = (grid.Masters[0], grid.Nodes[0].Driver);
        driver.Answers.Enqueue("Questions:\n1. Which color?");
        var request = grid.Create(Prompt, _first, []);
        _ = master.Link.StartTask(request);
        await Wait.UntilAsync(() => master.Observer.Approval > 0);
        master.Link.ResolveApproval(request.TaskId, master.Observer.Approval, RunAnswer.Declined);
        await master.ReachAsync(request.TaskId, RunPhase.Completed);
        await Assert.That(driver.Requests.Count).IsEqualTo(1);
    }

    /// <summary>The Master receives an acknowledgement before a fast answer can finish the task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AcknowledgesBeforeWakingTheRunner()
    {
        var messages = new UserMessages();
        var next = messages.Next;
        var acknowledged = false;
        await Assert.That(messages.Add("answer", () => acknowledged = !next.IsCompleted && messages.Waiting.Length == 0)).IsTrue();
        await Assert.That(acknowledged).IsTrue();
        await Assert.That(next.IsCompleted).IsTrue();
        await Assert.That(messages.Take()).IsEquivalentTo(["answer"]);
        await Assert.That(messages.TryClose()).IsTrue();
        await Assert.That(messages.Add("late", () => acknowledged = false)).IsFalse();
        await Assert.That(acknowledged).IsTrue();
    }

    /// <summary>Messages keep their order, and a task with one that waits does not end.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MessagesAreKept()
    {
        var messages = new UserMessages();
        var next = messages.Next;
        await Assert.That(messages.Add("one") && messages.Add("two")).IsTrue();
        await Assert.That(next.IsCompleted).IsTrue();
        await Assert.That(messages.Next.IsCompleted).IsFalse();
        await Assert.That(messages.TryClose()).IsFalse();
        await Assert.That(messages.Take()).IsEquivalentTo(["one", "two"]);
        await Assert.That(messages.TryClose()).IsTrue();
        await Assert.That(messages.Add("late")).IsFalse();
    }
}
