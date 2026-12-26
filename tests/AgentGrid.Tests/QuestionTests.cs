// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests which questions of an agent reach the user, and how the answers get back.</summary>
internal sealed class QuestionTests
{
    /// <summary>The member with the type of a message.</summary>
    private const string Kind = "type";

    /// <summary>The member with an answer.</summary>
    private const string Response = "response";

    /// <summary>A command that Codex wants to run.</summary>
    private const string Command = """{"command":"make"}""";

    /// <summary>A command for which Codex gives a reason.</summary>
    private const string Reasoned = """{"command":"make","reason":"It needs the network."}""";

    /// <summary>What Codex wants to know.</summary>
    private const string Question = """{"questions":[{"id":"c","header":"Color","question":"Which color?","options":[{"label":"Red","description":"Warm"}]}]}""";

    /// <summary>What Codex wants to do that its sandbox does not allow.</summary>
    private const string Access = """{"permissions":{"network":{"enabled":true}},"reason":"To download"}""";

    /// <summary>A form that only needs a yes.</summary>
    private const string EmptyForm = """{"serverName":"files","message":"Delete it?","requestedSchema":{"type":"object","properties":{}}}""";

    /// <summary>A form with a choice.</summary>
    private const string Form = """{"serverName":"files","message":"Which?","requestedSchema":{"type":"object","properties":{"color":{"type":"string","enum":["Red","Blue"]}}}}""";

    /// <summary>The call with which Codex asks about a command.</summary>
    private const string CommandQuestion = "item/commandExecution/requestApproval";

    /// <summary>The call with which Codex passes on the form of an MCP server.</summary>
    private const string FormQuestion = "mcpServer/elicitation/request";

    /// <summary>The first question of Claude.</summary>
    private const string ColorQuestion = """{"question":"Which color?","header":"Color","multiSelect":false,"options":[{"label":"Red","description":"Warm"},{"label":"Blue","description":""}]}""";

    /// <summary>What Claude wants to know.</summary>
    private const string Input = $$"""{"questions":[{{ColorQuestion}},{"question":"Which sizes?","header":"Sizes","multiSelect":true,"options":[]}]}""";

    /// <summary>The answer to the first question.</summary>
    private const string Red = "Red";

    /// <summary>The answer to the second question.</summary>
    private const string Sizes = "Small, Large";

    /// <summary>The number of questions of the fake agent.</summary>
    private const int QuestionCount = 3;

    /// <summary>The lane of the second sub-task.</summary>
    private const int SecondLane = 2;

    /// <summary>The node that works.</summary>
    private const string Node = "Claude Code";

    /// <summary>Its computer.</summary>
    private const string Host = "Studio PC";

    /// <summary>The agent.</summary>
    private static readonly AgentSpec _agent = new("id", AgentKind.Claude, "Agent", "agent", new Dictionary<string, string>());

    /// <summary>With AutoEdit only what Claude itself wants a person to decide is passed on.</summary>
    /// <param name="permission">The access.</param>
    /// <param name="tool">The tool.</param>
    /// <param name="extra">What Claude says about it.</param>
    /// <param name="questions">How often a person is asked.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(PermissionLevel.AutoEdit, "Bash", "", 0)]
    [Arguments(PermissionLevel.AutoEdit, "mcp__files__read", ",\"decision_reason_type\":\"other\"", 0)]
    [Arguments(PermissionLevel.AutoEdit, "Bash", ",\"decision_reason_type\":\"rule\"", 1)]
    [Arguments(PermissionLevel.AutoEdit, "Bash", ",\"decision_reason_type\":\"safetyCheck\"", 1)]
    [Arguments(PermissionLevel.AutoEdit, "Edit", ",\"blocked_path\":\"/etc/hosts\"", 1)]
    [Arguments(PermissionLevel.AutoEdit, "Bash", ",\"requires_user_interaction\":true", 1)]
    [Arguments(PermissionLevel.AutoEdit, "ExitPlanMode", "", 1)]
    [Arguments(PermissionLevel.Supervised, "Bash", "", 1)]
    internal async Task ClaudeAsksOnlyWhenItMatters(PermissionLevel permission, string tool, string extra, int questions)
    {
        var sink = new RecordingSink(true);
        var reply = await AskClaudeAsync(permission, tool, """{"command":"make"}""", extra, sink);
        await Assert.That(sink.Questions.Count).IsEqualTo(questions);
        await Assert.That(reply.GetProperty("behavior").GetString()).IsEqualTo("allow");
        await Assert.That(reply.GetProperty("updatedInput").GetRawText()).IsEqualTo("""{"command":"make"}""");
    }

    /// <summary>Claude gets each answer under its question, whatever its access is.</summary>
    /// <param name="permission">The access.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(PermissionLevel.AutoEdit)]
    [Arguments(PermissionLevel.Full)]
    internal async Task ClaudeGetsItsAnswers(PermissionLevel permission)
    {
        var sink = new RecordingSink(true, Red, Sizes);
        var reply = await AskClaudeAsync(permission, "AskUserQuestion", Input, string.Empty, sink);
        var updated = reply.GetProperty("updatedInput");
        await Assert.That(updated.GetProperty("answers").GetRawText()).IsEqualTo($$"""{"Which color?":"{{Red}}","Which sizes?":"{{Sizes}}"}""");
        await Assert.That(updated.GetProperty("questions").GetArrayLength()).IsEqualTo(sink.Wanted.Count);
        await Assert.That(sink.Wanted[0].Options).IsEquivalentTo([new QuestionOption(Red, "Warm"), new("Blue", string.Empty)]);
        await Assert.That(sink.Wanted[0].IsMultiple).IsFalse();
        await Assert.That(sink.Wanted[1].IsMultiple).IsTrue();
    }

    /// <summary>Claude hears it when the user does not want to answer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClaudeGoesOnWithoutAnAnswer()
    {
        var reply = await AskClaudeAsync(PermissionLevel.AutoEdit, "AskUserQuestion", Input, string.Empty, new(false));
        await Assert.That(reply.GetProperty("behavior").GetString()).IsEqualTo("deny");
        await Assert.That(reply.GetProperty("message").GetString()).Contains("does not want to answer");
    }

    /// <summary>With AutoEdit Codex only asks a person when it gives a reason, or wants to know something.</summary>
    /// <param name="method">The call.</param>
    /// <param name="question">The question.</param>
    /// <param name="questions">How often a person is asked.</param>
    /// <param name="expected">What Codex hears.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(CommandQuestion, Command, 0, """{"decision":"accept"}""")]
    [Arguments(CommandQuestion, Reasoned, 1, """{"decision":"accept"}""")]
    [Arguments("item/tool/requestUserInput", Question, 1, """{"answers":{"c":{"answers":["Red"]}}}""")]
    [Arguments("item/permissions/requestApproval", Access, 1, """{"permissions":{"network":{"enabled":true}}}""")]
    [Arguments(FormQuestion, EmptyForm, 1, """{"action":"accept","content":{}}""")]
    [Arguments(FormQuestion, Form, 1, """{"action":"accept","content":{"color":"Red"}}""")]
    internal async Task CodexGetsItsAnswers(string method, string question, int questions, string expected)
    {
        var sink = new RecordingSink(true, Red);
        var script = new CodexScript
        {
            Turn =
            [
                """{"method":"turn/started","params":{"threadId":"main","turn":{"id":"t","status":"inProgress","error":null}}}""",
                $$$"""{"id":7,"method":"{{{method}}}","params":{"threadId":"main",{{{question[1..]}}}}""",
            ],
            Rest = ["""{"method":"turn/completed","params":{"threadId":"main","turn":{"id":"t","status":"completed","error":null}}}"""],
        };
        var agent = new ScriptedAgent(script.Answer);
        var outcome = await new CodexDriver(agent.Start).RunAsync(_agent, CreateRequest(PermissionLevel.AutoEdit), sink, CancellationToken.None).WaitAsync(Wait.Patience);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Questions.Count).IsEqualTo(questions);
        var reply = Array.Find(agent.Received.ToArray(), static message => !message.TryGetProperty(nameof(method), out _));
        await Assert.That(reply.GetProperty("result").GetRawText()).IsEqualTo(expected);
    }

    /// <summary>Questions and answers travel between a node and its master.</summary>
    /// <param name="isAllowed">Whether the user answers.</param>
    /// <param name="expected">What the agent hears.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true, "Red;Small, Large;Rex")]
    [Arguments(false, "no answer")]
    internal async Task AnswersReachTheNode(bool isAllowed, string expected)
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var run = master.Start(FakeDriver.KnowPrompt);
        await master.ReachAsync(run, RunPhase.AwaitingApproval);
        var question = master.Observer.Question!;
        await Assert.That(question.Questions.Length).IsEqualTo(QuestionCount);
        await Assert.That(question.Questions[0].Options).IsEquivalentTo(FakeDriver.Questions[0].Options);
        master.Link.ResolveApproval(run, master.Observer.Approval, new(isAllowed, isAllowed ? [Red, Sizes, "Rex"] : []));
        await master.ReachAsync(run, RunPhase.Completed);
        await Assert.That(master.Observer.GetText(run)).IsEqualTo(expected);
    }

    /// <summary>The questions of two agents are one stack, and nothing is sent before each of them has its answer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AnswersAreSentTogether()
    {
        var sent = new List<(int Number, RunAnswer Answer)>();
        var deck = new QuestionDeckViewModel(approval => sent.Add((approval.Number, approval.GetAnswer())));
        var lane = new LaneViewModel(new(Guid.NewGuid(), 1), new("Paint", Node, Host, string.Empty, "Paint it."));
        deck.Add(new(lane, 1, new(new("Question", "Which color?"), FakeDriver.Questions)));
        deck.Add(new(lane, QuestionCount, new(new("Bash", "make"), [])));
        await Assert.That(deck.Position).IsEqualTo("Question 1 of 4");

        // Only one of the colors can be chosen, and own words replace the choice.
        var color = deck.Current!;
        await Assert.That(color.CanAnswer).IsFalse();
        color.Options[1].IsChosen = true;
        color.Options[0].IsChosen = true;
        await Assert.That(color.GetText()).IsEqualTo(Red);
        color.Own = "Green";
        await Assert.That(color.GetText()).IsEqualTo("Green");
        color.Options[0].IsChosen = true;
        await Assert.That(color.GetText()).IsEqualTo(Red);
        deck.Accept();

        var sizes = deck.Current!;
        await Assert.That(sizes.Subject).IsEqualTo("Sizes");
        foreach (var option in sizes.Options)
        {
            option.IsChosen = true;
        }

        deck.Skip();
        deck.Current!.Own = " Rex ";
        deck.Accept();
        await Assert.That(deck.Current!.IsPermission).IsTrue();
        deck.Accept();
        await Assert.That(sent).IsEmpty();
        await Assert.That(ReferenceEquals(deck.Current, sizes)).IsTrue();
        await Assert.That(deck.NextText).IsEqualTo("Send");
        deck.Accept();
        await Assert.That(deck.HasQuestions).IsFalse();
        await Assert.That(sent.ConvertAll(static item => item.Number)).IsEquivalentTo([1, QuestionCount]);
        await Assert.That(sent[0].Answer.Texts).IsEquivalentTo([Red, Sizes, "Rex"]);
        await Assert.That(sent[1].Answer.IsAllowed).IsTrue();
    }

    /// <summary>A question that needs no answer any more does not hold up the others.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EndedQuestionHoldsNothingUp()
    {
        var sent = new List<int>();
        var deck = new QuestionDeckViewModel(approval => sent.Add(approval.Number));
        var lane = new LaneViewModel(new(Guid.NewGuid(), 1), new("Paint", Node, Host, string.Empty, "Paint it."));
        var (first, second) = (new ApprovalViewModel(lane, 1, new(new("Bash", "make"), [])), new ApprovalViewModel(lane, QuestionCount, new(new("Bash", "test"), [])));
        deck.Add(first);
        deck.Add(second);
        deck.Refuse();
        await Assert.That(sent).IsEmpty();
        deck.Remove(second);
        await Assert.That(sent).IsEquivalentTo([1]);
        await Assert.That(first.GetAnswer().IsAllowed).IsFalse();
    }

    /// <summary>The card of an agent that works is before the ones that are done, and the orchestrator stays first.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WorkingCardsComeFirst()
    {
        var run = Guid.NewGuid();
        var thread = new ThreadViewModel(new(run, IsTask: true, Guid.NewGuid(), 0, RunPhase.Running, "do it"), Guid.NewGuid(), static (_, _) => { });
        string[] titles = ["one", "two", "three"];
        for (var index = 0; index < titles.Length; index++)
        {
            Apply(thread, FeedKind.Lane, index + 1, new LaneInfo(titles[index], Node, Host, string.Empty, "Do it."));
        }

        thread.SelectedLane = thread.Lanes[1];
        Apply(thread, FeedKind.Phase, 1, new PhaseChange(RunPhase.Completed));
        Apply(thread, FeedKind.Phase, titles.Length, new PhaseChange(RunPhase.Running));
        await Assert.That(ListTitles(thread)).IsEqualTo("Orchestrator, three, two, one");
        Apply(thread, FeedKind.Phase, SecondLane, new PhaseChange(RunPhase.AwaitingApproval));
        await Assert.That(ListTitles(thread)).IsEqualTo("Orchestrator, two, three, one");
        await Assert.That(thread.SelectedLane.Title).IsEqualTo(titles[0]);
    }

    /// <summary>The steps of an agent share one line until the user opens it, and the answers stay in view.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CommandsAreCollapsed()
    {
        var transcript = new Transcript();
        transcript.Add(new("Bash", "dotnet build\ndotnet test"));
        await Assert.That(transcript.Items[0].Text).IsEqualTo("Bash: dotnet build…");
        transcript.Add(new("Read", "a.cs"));
        transcript.Append(ItemKind.Answer, new("It works."));
        transcript.Complete();
        transcript.Add(new("Read", "b.cs"));
        await Assert.That(transcript.Items.Count).IsEqualTo(QuestionCount);
        var steps = (StepsItem)transcript.Items[0];
        await Assert.That(steps.Text).IsEqualTo("2 steps. Last: Read: a.cs");
        await Assert.That(steps.Details).IsEmpty();
        steps.IsExpanded = true;
        await Assert.That(steps.Details).IsEqualTo("Bash: dotnet build\ndotnet test\nRead: a.cs");
        await Assert.That(transcript.Items[1].Text).IsEqualTo("It works.");
    }

    /// <summary>Lists the cards.</summary>
    /// <param name="thread">The task.</param>
    /// <returns>Their titles.</returns>
    private static string ListTitles(ThreadViewModel thread)
    {
        var titles = new List<string>();
        foreach (var lane in thread.Lanes)
        {
            titles.Add(lane.Title);
        }

        return string.Join(", ", titles);
    }

    /// <summary>Tells a task about an event.</summary>
    /// <param name="thread">The task.</param>
    /// <param name="kind">The kind of event.</param>
    /// <param name="lane">The part of the task.</param>
    /// <param name="value">The content.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Apply(ThreadViewModel thread, FeedKind kind, int lane, object value) =>
        thread.Apply(new(thread.HostId, kind, new(thread.TaskId, lane), 0, null, value));

    /// <summary>Lets Claude ask one question.</summary>
    /// <param name="permission">The access.</param>
    /// <param name="tool">The tool.</param>
    /// <param name="input">Its input.</param>
    /// <param name="extra">What Claude says about it.</param>
    /// <param name="sink">Gives the answer.</param>
    /// <returns>What Claude hears.</returns>
    private static async Task<JsonElement> AskClaudeAsync(PermissionLevel permission, string tool, string input, string extra, RecordingSink sink)
    {
        var agent = new ScriptedAgent(message => message.GetProperty(Kind).GetString() switch
        {
            "user" =>
            [
                """{"type":"system","subtype":"init","session_id":"c-1"}""",
                $$$"""{"type":"control_request","request_id":"q-1","request":{"subtype":"can_use_tool","tool_name":"{{{tool}}}","input":{{{input}}}{{{extra}}}}}""",
            ],
            "control_response" => ["""{"type":"result","subtype":"success","is_error":false,"result":"Done","usage":{}}"""],
            _ => [],
        });
        _ = await new ClaudeDriver(agent.Start).RunAsync(_agent, CreateRequest(permission), sink, CancellationToken.None).WaitAsync(Wait.Patience);
        var reply = Array.Find(agent.Received.ToArray(), static message => message.GetProperty(Kind).GetString() == "control_response");
        return reply.GetProperty(Response).GetProperty(Response);
    }

    /// <summary>Creates a run.</summary>
    /// <param name="permission">The access.</param>
    /// <returns>The run.</returns>
    private static RunRequest CreateRequest(PermissionLevel permission) =>
        new(Guid.NewGuid(), "id", "Agent", string.Empty, string.Empty, permission, ".", string.Empty, "go", string.Empty, Guid.Empty, 0);
}
