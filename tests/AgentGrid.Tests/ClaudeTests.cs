// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how a run of Claude Code is started and followed to its end.</summary>
internal sealed class ClaudeTests
{
    /// <summary>The report that a workflow is at work.</summary>
    private const string Workflow =
        """{"type":"system","subtype":"background_tasks_changed","tasks":[{"task_id":"w","task_type":"local_workflow"},{"task_id":"a","task_type":"local_agent","ambient":true}]}""";

    /// <summary>The report that Claude has left a server running.</summary>
    private const string Server = """{"type":"system","subtype":"background_tasks_changed","tasks":[{"task_id":"s","task_type":"local_bash"}]}""";

    /// <summary>The report that nothing goes on beside Claude.</summary>
    private const string NoTasks = """{"type":"system","subtype":"background_tasks_changed","tasks":[]}""";

    /// <summary>The report that Claude works.</summary>
    private const string Running = """{"type":"system","subtype":"session_state_changed","state":"running"}""";

    /// <summary>The report that Claude has nothing left to do.</summary>
    private const string Idle = """{"type":"system","subtype":"session_state_changed","state":"idle"}""";

    /// <summary>The report that Claude waits for a person.</summary>
    private const string Asking = """{"type":"system","subtype":"session_state_changed","state":"requires_action"}""";

    /// <summary>The start of an answer.</summary>
    private const string Start = """{"type":"system","subtype":"init","session_id":"c-1","mcp_servers":[{"name":"files","status":"connected"}]}""";

    /// <summary>The question whether Claude may use a tool.</summary>
    private const string Question = """{"type":"control_request","request_id":"q-1","request":{"subtype":"can_use_tool","tool_name":"Bash","input":{"command":"dotnet test"}}}""";

    /// <summary>The text of the first answer.</summary>
    private const string FirstText = """{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"First"}},"parent_tool_use_id":null}""";

    /// <summary>The text of the second answer.</summary>
    private const string SecondText = """{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"Second"}},"parent_tool_use_id":null}""";

    /// <summary>The start of a message that is streamed.</summary>
    private const string Begin = """{"type":"stream_event","event":{"type":"message_start","message":{"id":"m-1"}},"parent_tool_use_id":null}""";

    /// <summary>The start of a message whose name is not that of the whole message.</summary>
    private const string OtherBegin = """{"type":"stream_event","event":{"type":"message_start","message":{"id":"m-0"}},"parent_tool_use_id":null}""";

    /// <summary>The whole message with the first text.</summary>
    private const string FirstWhole = """{"type":"assistant","message":{"id":"m-1","model":"big","content":[{"type":"text","text":"First"}]},"parent_tool_use_id":null}""";

    /// <summary>The whole message with the second text, which is not streamed.</summary>
    private const string SecondWhole = """{"type":"assistant","message":{"id":"m-2","model":"big","content":[{"type":"text","text":"Second"}]},"parent_tool_use_id":null}""";

    /// <summary>A whole message of a helper.</summary>
    private const string HelperWords = """
        {"type":"assistant","message":{"id":"h","model":"small","content":[{"type":"text","text":"I look."},{"type":"tool_use","name":"Grep","input":{"pattern":"TODO"}}]},"parent_tool_use_id":"t-1"}
        """;

    /// <summary>The end of the first answer. The models have worked for an earlier turn of the conversation too.</summary>
    private const string FirstEnd = """
        {"type":"result","subtype":"success","is_error":false,"result":"First","usage":{"input_tokens":4,"cache_read_input_tokens":3,"cache_creation_input_tokens":3,"output_tokens":1},"modelUsage":{"big":{"inputTokens":9,"cacheReadInputTokens":3,"cacheCreationInputTokens":3,"outputTokens":2}}}
        """;

    /// <summary>The end of the second answer. The models say what they have used in all, a helper with a model of its own too.</summary>
    private const string SecondEnd = """
        {"type":"result","subtype":"success","is_error":false,"result":"Second","usage":{"input_tokens":5,"output_tokens":1},"modelUsage":{"big":{"inputTokens":25,"outputTokens":4},"small":{"inputTokens":15,"outputTokens":3}}}
        """;

    /// <summary>What Claude writes first.</summary>
    private const string FirstWord = "First";

    /// <summary>What Claude writes when its helpers are done.</summary>
    private const string SecondWord = "Second";

    /// <summary>What Claude writes in all.</summary>
    private const string BothTexts = "First\n\nSecond";

    /// <summary>The kind of the message with an answer to a question.</summary>
    private const string Reply = "control_response";

    /// <summary>The kind of the message with the task.</summary>
    private const string Prompt = "user";

    /// <summary>The property with the kind of a message.</summary>
    private const string Kind = "type";

    /// <summary>The property with the content of a question or an answer.</summary>
    private const string Content = "response";

    /// <summary>The property with a question.</summary>
    private const string Request = "request";

    /// <summary>The property with the kind of a question or an answer.</summary>
    private const string Subtype = "subtype";

    /// <summary>More than a pipe holds.</summary>
    private const int LargeSize = 300_000;

    /// <summary>The time at which the account of the samples has usage again.</summary>
    private const long Reset = 1_900_000_000;

    /// <summary>The agent under test.</summary>
    private static readonly AgentSpec _agent = new("id", AgentKind.Claude, "Claude", "claude", new Dictionary<string, string> { ["OWN"] = "x" });

    /// <summary>What the first answer has used.</summary>
    private static readonly RunUsage _once = new(10, 1, 3);

    /// <summary>What both answers have used together.</summary>
    private static readonly RunUsage _twice = new(35, 6);

    /// <summary>A text that is larger than what a pipe holds.</summary>
    private static readonly string _large = new('z', LargeSize);

    /// <summary>How long a test waits for a server that never ends.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(0.1);

    /// <summary>The choices for a run become arguments of this process, and what is not chosen stays the owner's own.</summary>
    /// <param name="model">The model.</param>
    /// <param name="effort">The effort.</param>
    /// <param name="isUltracode">Whether Claude runs a whole workflow.</param>
    /// <param name="expected">The arguments for the choices.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("", "", false, "--permission-mode bypassPermissions")]
    [Arguments("opus", "", false, "--permission-mode bypassPermissions --model opus")]
    [Arguments("", "xhigh", false, "--permission-mode bypassPermissions --effort xhigh")]
    [Arguments("", "", true, """--permission-mode bypassPermissions --settings {"ultracode":true,"attribution":{"commit":"","pr":"","sessionUrl":false},"includeCoAuthoredBy":false}""")]
    [Arguments(
        "claude-opus-5-6",
        "max",
        true,
        "--permission-mode bypassPermissions --model claude-opus-5-6 --effort max "
        + """--settings {"ultracode":true,"attribution":{"commit":"","pr":"","sessionUrl":false},"includeCoAuthoredBy":false}""")]
    internal async Task ChoicesBecomeArguments(string model, string effort, bool isUltracode, string expected)
    {
        var agent = new ScriptedAgent(Script(Start, FirstEnd));
        var request = CreateRequest() with { Model = model, Effort = effort, IsUltracode = isUltracode };
        _ = await new ClaudeDriver(agent.Start).RunAsync(_agent, request, new RecordingSink(true), CancellationToken.None);
        await Assert.That(agent.Arguments).EndsWith(isUltracode ? expected : expected + """ --settings {"attribution":{"commit":"","pr":"","sessionUrl":false},"includeCoAuthoredBy":false}""");
        await Assert.That(agent.Arguments).StartsWith("-p --input-format stream-json --output-format stream-json --verbose --include-partial-messages --permission-prompt-tool stdio");
    }

    /// <summary>Every access has a mode of Claude.</summary>
    /// <param name="permission">The access.</param>
    /// <param name="expected">The mode.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(PermissionLevel.ReadOnly, "plan")]
    [Arguments(PermissionLevel.Supervised, "default")]
    [Arguments(PermissionLevel.AutoEdit, "acceptEdits")]
    [Arguments(PermissionLevel.Full, "bypassPermissions")]
    internal async Task AccessIsKept(PermissionLevel permission, string expected)
    {
        var arguments = ClaudeDriver.CreateArguments(CreateRequest() with { Permission = permission });
        await Assert.That(arguments[arguments.IndexOf("--permission-mode") + 1]).IsEqualTo(expected);
    }

    /// <summary>A version that says nothing about its state ends with its answer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AnswerEndsTheRun()
    {
        var agent = new ScriptedAgent(Script(Start, FirstText, FirstEnd));
        var request = CreateRequest() with { Instructions = "Be brief." };
        var (outcome, sink) = await RunAsync(agent, request);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Answer.ToString()).IsEqualTo(FirstWord);
        await Assert.That(sink.Used).IsEqualTo(_once);
        await Assert.That(sink.SessionId).IsEqualTo("c-1");
        await Assert.That(sink.HasStarted).IsTrue();
        var sent = agent.Received.ToArray();
        await Assert.That(Array.ConvertAll(sent, static message => message.GetProperty(Kind).GetString()!)).IsEquivalentTo(["control_request", Prompt]);
        await Assert.That(sent[0].GetProperty(Request).GetProperty("appendSystemPrompt").GetString()).IsEqualTo(ProviderIdentity.Combine("Be brief."));
        await Assert.That(sent[^1].GetProperty("message").GetProperty("content")[0].GetProperty("text").GetString()).IsEqualTo("go");

        // Without these variables Claude does not say when its helpers are done.
        await Assert.That(agent.Agent!.Environment.Keys).IsEquivalentTo(["OWN", "CLAUDE_CODE_EMIT_SESSION_STATE_EVENTS", "CLAUDE_CODE_BG_TASKS_REPORT_RUNNING"]);
    }

    /// <summary>An answer while a workflow still runs does not end the run. The one after the workflow does, in whatever order Claude reports.</summary>
    /// <param name="order">What is special about the order.</param>
    /// <param name="lines">What Claude reports after its first answer has begun.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("only the end is idle", new[] { Running, Workflow, FirstEnd, NoTasks, Running, Start, SecondText, SecondEnd, Idle })]
    [Arguments("idle after both answers", new[] { Running, Workflow, FirstEnd, Idle, NoTasks, Running, Start, SecondText, SecondEnd, Idle })]
    [Arguments("idle before the last answer", new[] { Running, Workflow, FirstEnd, Idle, NoTasks, Running, Start, SecondText, Idle, SecondEnd })]
    [Arguments("idle before both answers", new[] { Running, Workflow, Idle, FirstEnd, NoTasks, Start, SecondText, Idle, SecondEnd })]
    [Arguments("the workflow ends during the last answer", new[] { Running, Workflow, FirstEnd, Idle, Running, Start, SecondText, NoTasks, SecondEnd, Idle })]
    [Arguments("the workflow ends after the last answer", new[] { Running, Workflow, FirstEnd, Idle, Running, Start, SecondText, SecondEnd, Running, NoTasks, Idle })]
    [Arguments("no state at all", new[] { Workflow, FirstEnd, NoTasks, Start, SecondText, SecondEnd })]
    internal async Task WorkflowIsWaitedFor(string order, string[] lines)
    {
        var (outcome, sink) = await RunAsync(new(Script([Start, FirstText, .. lines])), CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Answer.ToString()).IsEqualTo(BothTexts).Because(order);
        await Assert.That(sink.Used).IsEqualTo(_twice).Because(order);
    }

    /// <summary>The report that Claude is done does not end a run that has no answer yet.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RunNeedsAnAnswer()
    {
        var (outcome, sink) = await RunAsync(new(Script(Idle, Running, Start, FirstText, Idle, FirstEnd)), CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Used).IsEqualTo(_once);
    }

    /// <summary>A helper can ask for a permission after the first answer, and Claude gets the decision.</summary>
    /// <param name="isAllowed">The decision.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task LateQuestionIsAnswered(bool isAllowed)
    {
        string[] rest = [Running, NoTasks, Start, SecondText, SecondEnd, Idle];
        string[] lines = [Running, Start, FirstText, Workflow, FirstEnd, Asking, Question];
        var agent = new ScriptedAgent(message => message.GetProperty(Kind).GetString() switch
        {
            Prompt => lines,
            Reply => rest,
            _ => [],
        });
        var sink = new RecordingSink(isAllowed);
        var outcome = await new ClaudeDriver(agent.Start).RunAsync(_agent, CreateRequest(), sink, CancellationToken.None);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Answer.ToString()).IsEqualTo(BothTexts);
        await Assert.That(sink.Questions).IsEquivalentTo([new RunActivity("Bash", "dotnet test")]);
        var answer = FindReplies(agent)[0].GetProperty(Content);
        await Assert.That(answer.GetProperty("request_id").GetString()).IsEqualTo("q-1");
        await Assert.That(answer.GetProperty(Content).GetProperty("behavior").GetString()).IsEqualTo(isAllowed ? "allow" : "deny");
        await Assert.That(answer.GetProperty(Content).TryGetProperty("updatedInput", out var input) ? input.GetRawText() : string.Empty)
            .IsEqualTo(isAllowed ? """{"command":"dotnet test"}""" : string.Empty);
    }

    /// <summary>A request that AgentGrid does not know is refused, because Claude would wait for the answer for ever.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnknownRequestIsRefused()
    {
        string[] lines = [Start, """{"type":"control_request","request_id":"e-1","request":{"subtype":"elicitation","mcp_server_name":"files","message":"Who are you?"}}"""];
        string[] rest = [FirstText, FirstEnd];
        var agent = new ScriptedAgent(message => message.GetProperty(Kind).GetString() switch
        {
            Prompt => lines,
            Reply => rest,
            _ => [],
        });
        var (outcome, sink) = await RunAsync(agent, CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Questions).IsEmpty();
        var answer = FindReplies(agent)[0].GetProperty(Content);
        await Assert.That(answer.GetProperty(Subtype).GetString()).IsEqualTo("error");
        await Assert.That(answer.GetProperty("request_id").GetString()).IsEqualTo("e-1");
        await Assert.That(answer.GetProperty("error").GetString()).IsNotEmpty();
    }

    /// <summary>An agent that ends after its answer has done its work, and one that ends before has not.</summary>
    /// <param name="isAnswered">Whether it gives an answer.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task EndOfTheOutputEndsTheRun(bool isAnswered)
    {
        string[] lines = [Running, Start, FirstText, Workflow];
        var (outcome, sink) = await ReadAsync(new(true), isAnswered ? [.. lines, FirstEnd] : lines);
        await Assert.That(outcome.Reason).IsEqualTo(isAnswered ? RunFailure.None : RunFailure.Agent);
        await Assert.That(outcome.Message.Length > 0).IsEqualTo(!isAnswered);
        await Assert.That(sink.Answer.ToString()).IsEqualTo(FirstWord);
    }

    /// <summary>The wait for more is limited when only a command runs, but not while Claude, a helper or a person is at work.</summary>
    /// <param name="hasLimit">Whether the wait is limited.</param>
    /// <param name="lines">What Claude reports.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false, new[] { Running, Start })]
    [Arguments(false, new[] { Running, Start, Server })]
    [Arguments(true, new[] { Start, Server, FirstEnd })]
    [Arguments(true, new[] { Running, Start, Server, FirstEnd, Idle })]
    [Arguments(true, new[] { Running, Start, Server, FirstEnd, Running })]
    [Arguments(false, new[] { Running, Start, Server, FirstEnd, Asking })]
    [Arguments(false, new[] { Running, Start, Server, FirstEnd, Idle, Running, Start })]
    [Arguments(false, new[] { Running, Start, Workflow, FirstEnd })]
    [Arguments(false, new[] { Running, Start, Workflow, FirstEnd, Idle })]
    [Arguments(true, new[] { Running, Start, Workflow, FirstEnd, Idle, NoTasks })]
    [Arguments(true, new[] { Start, Workflow, FirstEnd, HelperWords, NoTasks })]
    [Arguments(false, new[] { Running, Start, Workflow, FirstEnd, Idle, NoTasks, Start })]
    [Arguments(true, new[] { Running, Start, Workflow, FirstEnd, NoTasks, Start, Idle })]
    internal async Task WaitIsLimited(bool hasLimit, string[] lines)
    {
        await using var process = CreateProcess(lines);
        var turn = new ClaudeTurn(process, new RecordingSink(true), PermissionLevel.Full);
        while (await process.ReadLineAsync(CancellationToken.None))
        {
            await Assert.That(turn.Handle(CancellationToken.None)).IsNull();
        }

        await Assert.That(turn.Patience.HasValue).IsEqualTo(hasLimit);
    }

    /// <summary>A server that Claude leaves running does not keep the run open for ever.</summary>
    /// <param name="state">What Claude says about its state after the answer.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Idle)]
    [Arguments(Running)]
    internal async Task ServerDoesNotHoldTheRun(string state)
    {
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var process = new ScriptedAgent(Script(Running, Start, FirstText, Server, FirstEnd, state)).Start(_agent, string.Empty, []);
        await process.WriteAsync(Prompt, static (writer, kind) => writer.WriteString(Kind, kind), deadline.Token);
        var turn = new ClaudeTurn(process, new RecordingSink(true), PermissionLevel.Full) { CommandPatience = _patience };
        while (await process.ReadLineAsync(turn.Patience, deadline.Token))
        {
            await Assert.That(turn.Handle(deadline.Token)).IsNull();
        }

        await Assert.That(turn.Outcome).IsEqualTo(RunOutcome.Success);
    }

    /// <summary>The reason of a failure is what Claude lists as errors, else its answer, else the kind of its end.</summary>
    /// <param name="result">The end of the run.</param>
    /// <param name="expected">The reason.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"type":"result","subtype":"error_during_execution","is_error":true,"result":"Half done","errors":["No conversation x"]}""", "No conversation x")]
    [Arguments("""{"type":"result","subtype":"error_during_execution","is_error":false,"errors":["The tool crashed"]}""", "The tool crashed")]
    [Arguments("""{"type":"result","subtype":"success","is_error":true,"result":"API Error: 500","errors":[]}""", "API Error: 500")]
    [Arguments("""{"type":"result","subtype":"error_max_turns","is_error":true}""", "error_max_turns")]
    internal async Task FailureIsExplained(string result, string expected)
    {
        var (outcome, _) = await RunAsync(new(Script(Start, result)), CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.Failure(expected));
    }

    /// <summary>A failure of the further answer is the failure of the run.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LaterFailureCounts()
    {
        const string Failed = """{"type":"result","subtype":"error_during_execution","is_error":true,"errors":["It broke"]}""";
        var (outcome, _) = await RunAsync(new(Script(Running, Start, FirstText, Workflow, FirstEnd, NoTasks, Start, Idle, Failed)), CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.Failure("It broke"));
    }

    /// <summary>A run that ends because the account has no usage left says so, and when there is some again.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsageLimitIsNamed()
    {
        const string Limit = """{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":1900000000,"rateLimitType":"five_hour"}}""";
        const string Failed = """{"type":"result","subtype":"success","is_error":true,"result":"You've hit your session limit"}""";
        var (outcome, _) = await RunAsync(new(Script(Start, Limit, Failed)), CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.NoUsage("You've hit your session limit", AccountState.UsedUp, Reset));
        await Assert.That(outcome.Reason).IsEqualTo(RunFailure.UsageLimit);
    }

    /// <summary>A bill that is not paid is named too, although no time ends it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingCreditsAreNamed()
    {
        const string Unpaid = """{"type":"assistant","error":"billing_error","message":{"model":"<synthetic>","content":[{"type":"text","text":"Pay first"}]},"parent_tool_use_id":null}""";
        const string Failed = """{"type":"result","subtype":"success","is_error":true,"result":"Pay first"}""";
        var (outcome, sink) = await RunAsync(new(Script(Start, Unpaid, Failed)), CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.NoUsage("Pay first", AccountState.NoCredits, 0));
        await Assert.That(sink.Answer.Length).IsEqualTo(0);
    }

    /// <summary>A person is told when Claude works without the asked Ultracode, and the run goes on.</summary>
    /// <param name="settings">What Claude says about its settings.</param>
    /// <param name="isReported">Whether a person is told.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"subtype":"success","request_id":"agentgrid-settings","response":{"applied":{"ultracode":true,"ultracodeAvailable":true}}}""", false)]
    [Arguments("""{"subtype":"success","request_id":"agentgrid-settings","response":{"applied":{"ultracode":false,"ultracodeAvailable":false}}}""", true)]
    [Arguments("""{"subtype":"success","request_id":"agentgrid-settings","response":{}}""", true)]
    [Arguments("""{"subtype":"error","request_id":"agentgrid-settings","error":"Unsupported control request subtype: get_settings"}""", true)]
    internal async Task MissingUltracodeIsReported(string settings, bool isReported)
    {
        string[] lines = [Start, FirstText, FirstEnd];
        string[] reply = [$$"""{"type":"control_response","response":{{settings}}}"""];
        var agent = new ScriptedAgent(message => message.GetProperty(Kind).GetString() == Prompt
            ? lines
            : Array.FindAll(reply, _ => message.GetProperty(Request).GetProperty(Subtype).GetString() == "get_settings"));
        var (outcome, sink) = await RunAsync(agent, CreateRequest() with { IsUltracode = true });
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Activities.Exists(static activity => activity.Title == "Ultracode")).IsEqualTo(isReported);
    }

    /// <summary>A refused first question ends the run with its reason.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefusedStartEndsTheRun()
    {
        const string Refusal = """{"type":"control_response","response":{"subtype":"error","request_id":"agentgrid-init","error":"Not now"}}""";
        var (outcome, _) = await RunAsync(new(Script(Refusal)), CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.Failure("Not now"));
    }

    /// <summary>What helpers do is shown once for each step, and the rest shows that they are at work.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HelpersAreShown()
    {
        const string Review = """{"type":"system","subtype":"task_started","task_id":"w","task_type":"local_workflow","workflow_name":"review","description":"Reads the code"}""";
        const string Search = """{"type":"system","subtype":"task_progress","task_id":"a","description":"Searches"}""";
        const string Command = """{"type":"system","subtype":"task_started","task_id":"s","task_type":"local_bash","description":"npm start"}""";
        const string Upkeep = """{"type":"system","subtype":"task_started","task_id":"m","ambient":true,"description":"Tidies up"}""";
        var (_, sink) = await RunAsync(new(Script(Start, Review, Search, Search, Command, Upkeep, FirstEnd)), CreateRequest());
        await Assert.That(sink.Activities.FindAll(static a => a.Child is null)).IsEquivalentTo([new RunActivity("Workflow review", "Reads the code"), new RunActivity("Helper", "Searches")]);
        await Assert.That(sink.Signs).IsEqualTo(1);
    }

    /// <summary>Only Claude's own words are the answer. A helper shows which tools it uses.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task WordsOfHelpersAreNoAnswer()
    {
        const string Words = """{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"I look."}},"parent_tool_use_id":"t-1"}""";
        var (_, sink) = await RunAsync(new(Script(Start, Words, HelperWords, FirstText, FirstEnd)), CreateRequest());
        await Assert.That(sink.Answer.ToString()).IsEqualTo(FirstWord);
        await Assert.That(sink.Activities.FindAll(static a => a.Child is null)).IsEquivalentTo([new RunActivity("Grep", "TODO")]);
    }

    /// <summary>Native tool and task identifiers share a child; its public stream and usage stay outside the parent answer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NativeChildrenAreCorrelatedWithoutRepeatingText()
    {
        const string Spawn = """{"type":"assistant","message":{"id":"spawn","content":[{"type":"tool_use","id":"tool-1","""
            + """ "name":"Agent","input":{"description":"Reviewer","prompt":"private task input"}}]}}""";
        const string Started = """{"type":"system","subtype":"task_started","task_id":"task-1","tool_use_id":"tool-1","description":"Reviewing"}""";
        const string BeginChild = """{"type":"stream_event","parent_tool_use_id":"tool-1","event":{"type":"message_start","message":{"id":"child-message"}}}""";
        const string Piece = """{"type":"stream_event","parent_tool_use_id":"tool-1","event":{"delta":{"type":"text_delta","text":"Review complete"}}}""";
        const string Thinking = """{"type":"stream_event","parent_tool_use_id":"tool-1","event":{"delta":{"type":"thinking_delta","thinking":"private reasoning"}}}""";
        const string Whole = """{"type":"assistant","parent_tool_use_id":"tool-1","message":{"id":"child-message","content":[{"type":"text","""
            + """ "text":"Review complete"},{"type":"thinking","thinking":"private reasoning"},{"type":"tool_use","""
            + """ "name":"Grep","input":{"pattern":"TODO"}}],"usage":{"input_tokens":12,"output_tokens":4}}}""";
        const string End = """{"type":"system","subtype":"task_notification","task_id":"task-1","status":"completed","summary":"private reasoning"}""";
        var (outcome, sink) = await RunAsync(new(Script(Start, Spawn, Started, BeginChild, Piece, Thinking, Whole, Whole, End, End, FirstText, FirstEnd)), CreateRequest());
        var children = sink.Activities.FindAll(static a => a.Child is not null).ConvertAll(static a => a.Child!).ToArray();
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(Array.TrueForAll(children, child => child.Id == children[0].Id)).IsTrue();
        await Assert.That(Array.FindAll(children, static child => child.Text == "Review complete")).HasSingleItem();
        await Assert.That(Array.FindAll(children, static child => child.State == "Completed")).HasSingleItem();
        await Assert.That(Array.Exists(children, static child => child.Tool == "Grep")).IsTrue();
        const int Input = 12;
        const int Output = 4;
        await Assert.That(Array.Exists(children, static child => child.InputTokens == Input && child.OutputTokens == Output)).IsTrue();
        await Assert.That(Array.Exists(children, static child => child.Text.Contains("private", StringComparison.Ordinal))).IsFalse();
        await Assert.That(sink.Answer.ToString()).IsEqualTo(FirstWord);
    }

    /// <summary>Sparse task progress preserves native controls and messaging capabilities.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NativeChildControlsSurviveSparseProgress()
    {
        const string Started = """{"type":"system","subtype":"task_started","task_id":"child","task_type":"local_agent","accepts_messages":true,"description":"Started"}""";
        const string Progress = """{"type":"system","subtype":"task_progress","task_id":"child","description":"Progress"}""";
        var (_, sink) = await RunAsync(new(Script(Start, Started, Progress, FirstEnd)), CreateRequest());
        var children = sink.Activities.FindAll(static a => a.Child is not null).ConvertAll(static a => a.Child!).ToArray();
        const int Reports = 2;
        await Assert.That(children.Length).IsEqualTo(Reports);
        await Assert.That(children[0].ControlId).IsNotEqualTo(Guid.Empty);
        await Assert.That(children[1].ControlId).IsEqualTo(children[0].ControlId);
        await Assert.That(children[1].CanMessage).IsTrue();
    }

    /// <summary>Native local agents can first appear in a background task snapshot.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NativeChildSnapshotsExposeOnlyAgentControls()
    {
        const string Snapshot = """{"type":"system","subtype":"background_tasks_changed","tasks":[{"task_id":"child","task_type":"local_agent"},{"task_id":"command","task_type":"local_bash"}]}""";
        var (_, sink) = await RunAsync(new(Script(Start, Snapshot, NoTasks, FirstEnd)), CreateRequest());
        var child = sink.Activities.Find(static activity => activity.Child is not null).Child!;
        await Assert.That(child.ControlId).IsNotEqualTo(Guid.Empty);
        await Assert.That(child.CanMessage).IsFalse();
    }

    /// <summary>Explicit unsuccessful child notifications preserve their native state.</summary>
    /// <param name="status">The CLI state.</param>
    /// <param name="expected">The normalized state.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("failed", "Failed")]
    [Arguments("stopped", "Stopped")]
    internal async Task NativeChildTerminalStatesArePreserved(string status, string expected)
    {
        var end = $$"""{"type":"system","subtype":"task_notification","task_id":"child","status":"{{status}}"}""";
        var (_, sink) = await RunAsync(new(Script(Start, end, FirstEnd)), CreateRequest());
        await Assert.That(sink.Activities.Find(static activity => activity.Child is not null).Child!.State).IsEqualTo(expected);
    }

    /// <summary>Child identifiers cannot collide when a later process reuses its local tool identifier.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NativeChildIdentifiersAreScopedToTheProcess()
    {
        const string End = """{"type":"system","subtype":"task_notification","task_id":"child","status":"completed"}""";
        var (_, first) = await RunAsync(new(Script(Start, End, FirstEnd)), CreateRequest());
        var (_, second) = await RunAsync(new(Script(Start, End, FirstEnd)), CreateRequest());
        await Assert.That(first.Activities.Find(static activity => activity.Child is not null).Child!.Id)
            .IsNotEqualTo(second.Activities.Find(static activity => activity.Child is not null).Child!.Id);
    }

    /// <summary>Text that Claude did not stream arrives too, and streamed text only once.</summary>
    /// <param name="expected">The answer.</param>
    /// <param name="lines">What Claude reports.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(FirstWord, new[] { Begin, FirstText, FirstWhole, FirstEnd })]
    [Arguments(FirstWord, new[] { FirstText, FirstWhole, FirstEnd })]
    [Arguments(FirstWord, new[] { OtherBegin, FirstText, FirstWhole, FirstEnd })]
    [Arguments(BothTexts, new[] { Begin, FirstText, FirstWhole, SecondWhole, SecondEnd })]
    [Arguments(BothTexts, new[] { Begin, FirstText, SecondWhole, SecondEnd })]
    [Arguments(SecondWord, new[] { SecondWhole, SecondEnd })]
    [Arguments("Context: 12%", new[] { """{"type":"result","subtype":"success","is_error":false,"result":"Context: 12%"}""" })]
    [Arguments("", new[] { """{"type":"result","subtype":"success","is_error":false,"result":""}""" })]
    internal async Task TextIsNeverLost(string expected, string[] lines)
    {
        var (outcome, sink) = await RunAsync(new(Script([Start, .. lines])), CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Answer.ToString()).IsEqualTo(expected);
    }

    /// <summary>Lines that are no messages do no harm.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NotesAreSkipped()
    {
        var (outcome, sink) = await RunAsync(new(Script("Debugger attached.", string.Empty, "\r", Start, "[note] retry", FirstText, "\t", FirstEnd)), CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Answer.ToString()).IsEqualTo(FirstWord);
    }

    /// <summary>An agent that ends while it still gets the task has said why.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EarlyEndIsExplained()
    {
        await using var input = new AnonymousPipeServerStream(PipeDirection.Out);
        input.DisposeLocalCopyOfClientHandle();
        await using var output = new MemoryStream("""{"type":"result","subtype":"error_during_execution","is_error":true,"errors":["No conversation found"]}"""u8.ToArray());
        var outcome = await new ClaudeDriver((_, _, _) => new(input, output)).RunAsync(_agent, CreateRequest(), new RecordingSink(true), CancellationToken.None);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Failure("No conversation found"));
    }

    /// <summary>A large task and a large first message pass each other, although neither side reads before it has written.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LargeTaskArrives()
    {
        string[] greeting = [$$$$"""{"type":"control_response","response":{"subtype":"success","request_id":"agentgrid-init","response":{"output_style":"{{{{_large}}}}"}}}"""];
        string[] lines = [Start, FirstText, FirstEnd];
        var agent = new ScriptedAgent(message => message.GetProperty(Kind).GetString() == Prompt ? lines : greeting);
        var (outcome, _) = await RunAsync(agent, CreateRequest() with { Prompt = _large });
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(agent.Received.ToArray()[^1].GetRawText().Length).IsGreaterThan(_large.Length);
    }

    /// <summary>A run that is stopped ends at once, also while a person is asked.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StopEndsTheRun()
    {
        using var stop = new CancellationTokenSource();
        var agent = new ScriptedAgent(message => message.GetProperty(Kind).GetString() == Prompt ? StopLater(stop) : []);
        await Assert.That(async () => await new ClaudeDriver(agent.Start).RunAsync(_agent, CreateRequest(), new RecordingSink(true), stop.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>Stops a run while a question of the agent is open.</summary>
    /// <param name="stop">Stops the run.</param>
    /// <returns>The lines of the agent.</returns>
    private static IEnumerable<string> StopLater(CancellationTokenSource stop)
    {
        yield return Start;
        yield return Question;
        stop.Cancel();
    }

    /// <summary>Finds the answers that the agent got to its questions.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>The answers.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JsonElement[] FindReplies(ScriptedAgent agent) =>
        Array.FindAll(agent.Received.ToArray(), static message => message.GetProperty(Kind).GetString() == Reply);

    /// <summary>Creates an agent that writes some lines when it gets the task.</summary>
    /// <param name="lines">The lines.</param>
    /// <returns>The script.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Func<JsonElement, IEnumerable<string>> Script(params string[] lines) => message => message.GetProperty(Kind).GetString() == Prompt ? lines : [];

    /// <summary>Creates a run.</summary>
    /// <returns>The run.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static RunRequest CreateRequest() =>
        new(Guid.NewGuid(), "id", "Claude", string.Empty, string.Empty, PermissionLevel.Full, ".", string.Empty, "go", string.Empty, Guid.Empty, 0);

    /// <summary>Creates an agent that has already written everything and ended.</summary>
    /// <param name="lines">What it has written.</param>
    /// <returns>The agent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static AgentProcess CreateProcess(string[] lines) => new(Stream.Null, new MemoryStream(Encoding.UTF8.GetBytes(string.Join('\n', lines))));

    /// <summary>Runs an agent that ends after some lines.</summary>
    /// <param name="sink">Receives the reports.</param>
    /// <param name="lines">The lines.</param>
    /// <returns>How the run ended, and what was reported.</returns>
    private static async Task<(RunOutcome Outcome, RecordingSink Sink)> ReadAsync(RecordingSink sink, string[] lines) =>
        (await new ClaudeDriver((_, _, _) => CreateProcess(lines)).RunAsync(_agent, CreateRequest(), sink, CancellationToken.None), sink);

    /// <summary>Runs an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="request">The run.</param>
    /// <returns>How the run ended, and what was reported.</returns>
    private static async Task<(RunOutcome Outcome, RecordingSink Sink)> RunAsync(ScriptedAgent agent, RunRequest request)
    {
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var sink = new RecordingSink(true);
        return (await new ClaudeDriver(agent.Start).RunAsync(_agent, request, sink, deadline.Token), sink);
    }
}
