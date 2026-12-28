// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the Pi agent.</summary>
internal sealed class PiTests
{
    /// <summary>The call that asks for the settings of the conversation.</summary>
    private const string StateCall = "get_state";

    /// <summary>The call that lists the models.</summary>
    private const string ModelsCall = "get_available_models";

    /// <summary>The call with the task.</summary>
    private const string PromptCall = "prompt";

    /// <summary>What Pi reports when it has nothing left to do.</summary>
    private const string Settled = """{"type":"agent_settled","aborted":false}""";

    /// <summary>What Pi reports when the model has answered.</summary>
    private const string Answered = """{"type":"message_end","message":{"role":"assistant","stopReason":"stop","usage":{"input":1,"output":2}}}""";

    /// <summary>What Pi reports when the model has failed.</summary>
    private const string Failed = """{"type":"message_end","message":{"role":"assistant","stopReason":"error","errorMessage":"Rate limit reached.","usage":{"input":0,"output":0}}}""";

    /// <summary>The agent under test.</summary>
    private static readonly AgentSpec _agent = new("id", AgentKind.Pi, "Pi", "pi", new Dictionary<string, string>());

    /// <summary>Pi publishes its models, efforts and commands.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentIsDescribed()
    {
        var agent = new ScriptedAgent(Answer);
        var found = await new PiDriver(agent.Start).ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(found.Problem).IsEmpty();
        var models = Array.ConvertAll(found.Models, static model => $"{model.Id} {model.Name} {model.IsDefault} {model.DefaultEffort} {string.Join('+', model.Efforts)}");
        await Assert.That(models).IsEquivalentTo(["lab/big Big False high off+minimal+low+medium+high", "own/big Own True high minimal+high", "lab/plain Plain False  "]);
        await Assert.That(found.Skills[0].Name).IsEqualTo("fix-tests");
        await Assert.That(agent.Arguments).IsEqualTo("--mode rpc --no-session --no-approve");
        await Assert.That(Array.ConvertAll(agent.Received.ToArray(), GetCommand)).IsEquivalentTo([StateCall, "get_commands", ModelsCall]);
    }

    /// <summary>The model says which efforts it has, and they are listed from the lowest to the highest. The two highest ones exist only when they have a name.</summary>
    /// <param name="model">What Pi says about the model.</param>
    /// <param name="expected">The efforts.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("\"reasoning\":true", "off minimal low medium high")]
    [Arguments("\"reasoning\":true,\"thinkingLevelMap\":null", "off minimal low medium high")]
    [Arguments("\"reasoning\":true,\"thinkingLevelMap\":{}", "off minimal low medium high")]
    [Arguments("\"reasoning\":true,\"thinkingLevelMap\":{\"off\":null,\"minimal\":null,\"high\":\"hard\"}", "low medium high")]
    [Arguments("\"reasoning\":true,\"thinkingLevelMap\":{\"max\":\"max\",\"xhigh\":null,\"low\":\"low\"}", "off minimal low medium high max")]
    [Arguments("\"thinkingLevelMap\":{\"max\":\"most\",\"xhigh\":\"more\",\"off\":null},\"reasoning\":true", "minimal low medium high xhigh max")]
    [Arguments("\"reasoning\":false,\"thinkingLevelMap\":{\"xhigh\":\"xhigh\"}", "")]
    [Arguments("\"name\":\"Plain\"", "")]
    internal async Task EffortsFollowTheModel(string model, string expected)
    {
        var agent = Replace(ModelsCall, $$"""{"models":[{"id":"big","provider":"lab",{{model}}}]}""");
        var found = await new PiDriver(agent.Start).ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(string.Join(' ', found.Models[0].Efforts)).IsEqualTo(expected);
        await Assert.That(found.Models[0].DefaultEffort).IsEqualTo(expected.Contains("high", StringComparison.Ordinal) ? "high" : string.Empty);
    }

    /// <summary>Without a model of its own, Pi marks none. An effort that a model does not have is not its default.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnknownChoiceIsNotMarked()
    {
        var agent = Replace(StateCall, """{"sessionId":"p-1","thinkingLevel":"max"}""");
        var found = await new PiDriver(agent.Start).ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(found.Models).IsNotEmpty();
        await Assert.That(Array.Exists(found.Models, static model => model.IsDefault || model.DefaultEffort.Length > 0)).IsFalse();
    }

    /// <summary>Without a model, Pi says how to sign in.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SignInIsAskedFor()
    {
        var found = await new PiDriver(Replace(ModelsCall, """{"models":[]}""").Start).ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(found.Problem).Contains("pi auth login");
    }

    /// <summary>A run chooses the model, streams the answer and ends when Pi has nothing left to do.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RunStreams()
    {
        var agent = new ScriptedAgent(Answer);
        var sink = new RecordingSink(true);
        var request = CreateRequest(PermissionLevel.Full) with { Model = "lab/big/new", Effort = "high" };
        var outcome = await new PiDriver(agent.Start).RunAsync(_agent, request, sink, CancellationToken.None);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Answer.ToString()).IsEqualTo("Done");
        await Assert.That(sink.Activities[0]).IsEqualTo(new("bash", "ls"));
        await Assert.That(sink.SessionId).IsEqualTo("p-1");
        var model = Array.Find(agent.Received.ToArray(), static message => GetCommand(message) == "set_model");
        await Assert.That(model.GetProperty("provider").GetString()).IsEqualTo("lab");
        await Assert.That(model.GetProperty("modelId").GetString()).IsEqualTo("big/new");
    }

    /// <summary>Pi receives mediated recall without enabling external MCP servers.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MemoryContextInPiPrompt()
    {
        const string context = "The observatory panels use cobalt ceramic insulation.";
        var agent = new ScriptedAgent(Answer);
        var request = CreateRequest(PermissionLevel.ReadOnly) with { SharedMemory = true, Instructions = context };
        var outcome = await new PiDriver(agent.Start).RunAsync(_agent, request, new RecordingSink(true), CancellationToken.None);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        var prompt = Array.Find(agent.Received.ToArray(), static message => GetCommand(message) == PromptCall);
        await Assert.That(prompt.GetProperty("message").GetString()).Contains(context);
        await Assert.That(PiDriver.CreateArguments(request) ?? []).Contains("--no-mcp").And.Contains("read,grep,find,ls");
    }

    /// <summary>Each answer of the model tells its own tokens, and the run adds them up. What comes from the cache was read as well.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsageIsAddedUp()
    {
        const int Input = 114;
        const int Output = 9;
        const string First = """{"type":"message_end","message":{"role":"assistant","stopReason":"toolUse","usage":{"input":3,"output":7,"cacheRead":100,"cacheWrite":10}}}""";
        var (sink, outcome) = await RunAsync(First, """{"type":"message_end","message":{"role":"toolResult"}}""", Answered, Settled);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Used).IsEqualTo(new(Input, Output));
    }

    /// <summary>Explicit cache reads are retained while a missing field remains unknown.</summary>
    /// <param name="cache">The optional cache field.</param>
    /// <param name="expected">The reported cache reads.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(",\"cacheRead\":0", 0L)]
    [Arguments(",\"cacheRead\":100", 100L)]
    [Arguments("", null)]
    internal async Task PreservesCacheReads(string cache, long? expected)
    {
        var answer = $$$$"""{"type":"message_end","message":{"role":"assistant","stopReason":"stop","usage":{"input":1,"output":2{{{{cache}}}}}}}""";
        var (sink, _) = await RunAsync(answer, Settled);
        await Assert.That(sink.Used.CachedInputTokens).IsEqualTo(expected);
    }

    /// <summary>Only the end of the last answer counts, because Pi tries again by itself.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LastAnswerDecides()
    {
        var (_, outcome) = await RunAsync(Failed, Answered, Settled);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        (_, outcome) = await RunAsync(Answered, Failed, Settled);
        await Assert.That(outcome.Reason).IsEqualTo(RunFailure.UsageLimit);
        await Assert.That(outcome.Message).Contains("Rate limit reached.");
    }

    /// <summary>Work that something has stopped is not reported as done.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StoppedWorkIsNotDone()
    {
        const string Aborted = """{"type":"agent_settled","aborted":true}""";
        var (_, outcome) = await RunAsync(Answered, Aborted);
        await Assert.That(outcome.Reason).IsEqualTo(RunFailure.Agent);
        await Assert.That(outcome.Message).Contains("stopped");
        (_, outcome) = await RunAsync(Failed, Aborted);
        await Assert.That(outcome.Message).Contains("Rate limit reached.");
    }

    /// <summary>Pi cannot ask, so it only runs when it may do everything or can be limited to reading.</summary>
    /// <param name="permission">The access.</param>
    /// <param name="expected">The arguments, or null when Pi is refused.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(PermissionLevel.Full, "--mode rpc")]
    [Arguments(PermissionLevel.ReadOnly, "--mode rpc --tools read,grep,find,ls --no-mcp --no-approve")]
    [Arguments(PermissionLevel.AutoEdit, null)]
    [Arguments(PermissionLevel.Supervised, null)]
    internal async Task AccessIsKept(PermissionLevel permission, string? expected)
    {
        var arguments = PiDriver.CreateArguments(CreateRequest(permission));
        await Assert.That(arguments is null ? null : string.Join(' ', arguments)).IsEqualTo(expected);
    }

    /// <summary>Creates a run.</summary>
    /// <param name="permission">The access.</param>
    /// <returns>The run.</returns>
    private static RunRequest CreateRequest(PermissionLevel permission) =>
        new(Guid.NewGuid(), "id", "Pi", string.Empty, string.Empty, permission, ".", string.Empty, "go", string.Empty, Guid.Empty, 0);

    /// <summary>Gets the call of a message.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The call.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GetCommand(JsonElement message) => message.GetProperty("type").GetString()!;

    /// <summary>Creates the line with the answer to a call.</summary>
    /// <param name="message">The call.</param>
    /// <param name="data">The answer.</param>
    /// <returns>The line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Respond(JsonElement message, string data) =>
        $$"""{"id":"{{message.GetProperty("id").GetString()}}","type":"response","command":"{{GetCommand(message)}}","success":true,"data":{{data}}}""";

    /// <summary>Creates an agent that answers one call in another way.</summary>
    /// <param name="command">The call.</param>
    /// <param name="data">The answer.</param>
    /// <returns>The agent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ScriptedAgent Replace(string command, string data) => new(message => GetCommand(message) == command ? [Respond(message, data)] : Answer(message));

    /// <summary>Carries out a run.</summary>
    /// <param name="reports">What Pi reports after it has accepted the task.</param>
    /// <returns>What was received, and how the run ended.</returns>
    private static async Task<(RecordingSink Sink, RunOutcome Outcome)> RunAsync(params string[] reports)
    {
        var agent = new ScriptedAgent(message => GetCommand(message) == PromptCall ? [Respond(message, "{}"), .. reports] : Answer(message));
        var sink = new RecordingSink(true);
        var run = new PiDriver(agent.Start).RunAsync(_agent, CreateRequest(PermissionLevel.Full), sink, CancellationToken.None);
        return (sink, await run.WaitAsync(Wait.Patience));
    }

    /// <summary>Answers like Pi.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The lines.</returns>
    private static IEnumerable<string> Answer(JsonElement message)
    {
        var command = GetCommand(message);
        yield return Respond(message, command switch
        {
            ModelsCall => """
                {"models":[{"id":"big","name":"Big","provider":"lab","reasoning":true},{"id":"big","name":"Own","provider":"own","reasoning":true,
                "thinkingLevelMap":{"off":null,"low":null,"medium":null,"xhigh":null}},{"id":"plain","name":"Plain","provider":"lab","reasoning":false}]}
                """.ReplaceLineEndings(string.Empty),
            "get_commands" => """{"commands":[{"name":"skill:fix-tests","description":"Fixes them"}]}""",
            StateCall => """{"sessionId":"p-1","model":{"id":"big","provider":"own"},"thinkingLevel":"high"}""",
            _ => "{}",
        });
        if (command != PromptCall)
        {
            yield break;
        }

        yield return """{"type":"message_update","assistantMessageEvent":{"type":"text_delta","delta":"Done"}}""";
        yield return """{"type":"tool_execution_start","toolCallId":"c","toolName":"bash","args":{"command":"ls"}}""";
        yield return Answered;
        yield return Settled;
    }
}
