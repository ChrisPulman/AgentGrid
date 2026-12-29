// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the agents that speak the Agent Client Protocol.</summary>
internal sealed class AcpTests
{
    /// <summary>The settings a session starts with.</summary>
    private const string Options = """
        "configOptions":[
        {"id":"model","category":"model","type":"select","currentValue":"small","options":[{"group":"g","name":"G","options":[{"value":"small","name":"Small"},{"value":"large","name":"Large"}]}]},
        {"id":"reasoning_effort","category":"thought_level","type":"select","currentValue":"low","options":[{"value":"low","name":"Low"},{"value":"high","name":"High"}]},
        {"id":"mode","category":"mode","type":"select","currentValue":"https://modes#autopilot","options":[{"value":"https://modes#agent","name":"Agent"},{"value":"https://modes#plan","name":"Plan"},{"value":"https://modes#autopilot","name":"Autopilot"}]},
        {"id":"allow_all","type":"select","currentValue":"on","options":[{"value":"on","name":"On"},{"value":"off","name":"Off"}]}]
        """;

    /// <summary>What the agent says about itself.</summary>
    private const string Features = """
        {"protocolVersion":1,"agentInfo":{"name":"x","version":"1.2.3"},"authMethods":[{"id":"login"}],
        "agentCapabilities":{"loadSession":true,"promptCapabilities":{"image":true},"sessionCapabilities":{"delete":{}}}}
        """;

    /// <summary>What the agent asks before it changes the file.</summary>
    private const string Question = """
        {"jsonrpc":"2.0","id":"ask-1","method":"session/request_permission","params":{"sessionId":"s-1","toolCall":{"toolCallId":"t"},"options":[
        {"optionId":"always","kind":"allow_always","name":"Always"},{"optionId":"yes","kind":"allow_once","name":"Yes"},{"optionId":"no","kind":"reject_once","name":"No"}]}}
        """;

    /// <summary>The file the agent changes.</summary>
    private const string FileName = "a.txt";

    /// <summary>The end of a turn.</summary>
    private const string TurnEnd = """{"stopReason":"end_turn"}""";

    /// <summary>The call with the prompt.</summary>
    private const string PromptCall = "session/prompt";

    /// <summary>The member with the parameters of a call.</summary>
    private const string Parameters = "params";

    /// <summary>The tokens the agent reads.</summary>
    private const int InputTokens = 3;

    /// <summary>The tokens the agent writes.</summary>
    private const int OutputTokens = 4;

    /// <summary>How long to wait for commands that never come.</summary>
    private static readonly TimeSpan _short = TimeSpan.FromMilliseconds(100);

    /// <summary>The product under test.</summary>
    private static readonly AgentProduct _product = AgentProducts.Find(AgentKind.Copilot);

    /// <summary>The agent under test. Its settings folder does not exist, so nothing comes from the user who runs the tests.</summary>
    private static readonly AgentSpec _agent = FakeCopilot.Describe(Path.Combine(AppContext.BaseDirectory, "no-settings"));

    /// <summary>
    /// An agent publishes its models, efforts and commands, and the question leaves no conversation behind.
    /// Copilot is asked in its server mode first, which has nothing to say here, and its commands are no skills.
    /// </summary>
    /// <param name="kind">The product.</param>
    /// <param name="starts">The arguments of each start.</param>
    /// <param name="variable">A variable that the product needs.</param>
    /// <param name="skills">The skills that are found.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(AgentKind.OpenCode, "acp", "OPENCODE_CONFIG_CONTENT", "release-notes")]
    [Arguments(AgentKind.Copilot, "--headless --no-auto-update --log-level none --stdio; --acp", "COPILOT_AUTO_UPDATE", "")]
    internal async Task AgentIsDescribed(AgentKind kind, string starts, string variable, string skills)
    {
        var product = AgentProducts.Find(kind);
        var agent = new ScriptedAgent(static message => Answer(message));
        var found = await new AcpDriver(product, agent.Start).ProbeAsync(_agent with { Kind = kind }, CancellationToken.None);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(found.Kind).IsEqualTo(kind);
        await Assert.That(found.Version).IsEqualTo("1.2.3");
        var models = Array.ConvertAll(found.Models, static model => $"{model.Id} {model.IsDefault} {string.Join('+', model.Efforts)}");
        await Assert.That(models).IsEquivalentTo(["small True low+high", "large False low+high"]);
        await Assert.That(string.Join(' ', Array.ConvertAll(found.Skills, static skill => skill.Name))).IsEqualTo(skills);
        await Assert.That(string.Join("; ", agent.Starts)).IsEqualTo(starts);
        await Assert.That(agent.Agent!.Environment).ContainsKey(variable);
        await Assert.That(agent.Find("session/delete")).HasSingleItem();
    }

    /// <summary>An agent that is not signed in says how to do it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SignInIsAskedFor()
    {
        var agent = new ScriptedAgent(static message => GetMethod(message) == "session/new"
            ? [$$$"""{"jsonrpc":"2.0","id":{{{message.GetProperty("id")}}},"error":{"code":-32000,"message":"Authentication required"}}"""]
            : Answer(message));
        var found = await new AcpDriver(_product, agent.Start).ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(found.Problem).Contains("copilot login");
    }

    /// <summary>The access level answers the agent, or passes the question on.</summary>
    /// <param name="permission">The access.</param>
    /// <param name="answer">What a person would answer.</param>
    /// <param name="questions">How often a person is asked.</param>
    /// <param name="decision">What the agent hears.</param>
    /// <param name="mode">The mode of the agent.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(PermissionLevel.Supervised, true, 1, "yes", "agent")]
    [Arguments(PermissionLevel.Supervised, false, 1, "no", "agent")]
    [Arguments(PermissionLevel.AutoEdit, false, 0, "yes", "agent")]
    [Arguments(PermissionLevel.ReadOnly, true, 0, "no", "plan")]
    [Arguments(PermissionLevel.Full, false, 0, "yes", "")]
    internal async Task AccessDecides(PermissionLevel permission, bool answer, int questions, string decision, string mode)
    {
        using var folder = new TestFolder();
        var agent = new ScriptedAgent(message => Answer(message, Path.Combine(folder.Path, FileName)));
        var sink = new RecordingSink(answer);
        var request = CreateRequest(folder.Path, permission) with { Model = "large", Effort = "high", Instructions = "Be brief." };
        var outcome = await new AcpDriver(_product, agent.Start).RunAsync(_agent, request, sink, CancellationToken.None);

        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Questions.Count).IsEqualTo(questions);
        await Assert.That(sink.Answer.ToString()).IsEqualTo($"Decision: \"{decision}\"");
        await Assert.That(sink.Reasoning.ToString()).IsEqualTo("Hm");
        await Assert.That(sink.Activities).HasSingleItem();
        await Assert.That(sink.SessionId).IsEqualTo("s-1");
        await Assert.That(sink.Used).IsEqualTo(new(InputTokens, OutputTokens));
        var prompt = agent.Find(PromptCall)[0].GetProperty(Parameters).GetProperty("prompt")[0].GetProperty("text").GetString();
        await Assert.That(prompt).IsEqualTo($"{ProviderIdentity.Combine("Be brief.")}\n\ngo");
        var changes = Array.ConvertAll(agent.Find("session/set_config_option"), static call => call.GetProperty(Parameters));
        string[] access = mode.Length == 0 ? [] : ["allow_all=off", $"mode=https://modes#{mode}"];
        string[] expected = ["model=large", "reasoning_effort=high", .. access];
        await Assert.That(Array.ConvertAll(changes, static change => $"{change.GetProperty("configId")}={change.GetProperty("value")}")).IsEquivalentTo(expected);
    }

    /// <summary>Every ACP product can reject optional MCP parameters without losing mediated context or repeating the prompt.</summary>
    /// <param name="kind">The ACP product.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(AgentKind.Copilot)]
    [Arguments(AgentKind.OpenCode)]
    [Arguments(AgentKind.Grok)]
    [Arguments(AgentKind.Antigravity)]
    [Arguments(AgentKind.Muse)]
    [Arguments(AgentKind.Kiro)]
    [Arguments(AgentKind.Fx)]
    [Arguments(AgentKind.Other)]
    internal async Task MemoryFallbackBeforePrompt(AgentKind kind)
    {
        const string open = "session/new";
        const string servers = "mcpServers";
        const string context = "The observatory panels use cobalt ceramic insulation.";
        const string features = """{"protocolVersion":1,"authMethods":[{"id":"cached_token"},{"id":"oauth-personal"}],"agentCapabilities":{"mcpCapabilities":{"http":true}}}""";
        using var folder = new TestFolder();
        var agent = new ScriptedAgent(static message => GetMethod(message) switch
        {
            "initialize" => [Result(message, features)],
            "authenticate" => [Result(message, "{}")],
            open when message.GetProperty(Parameters).GetProperty(servers).GetArrayLength() > 0 =>
                [$$$"""{"jsonrpc":"2.0","id":{{{message.GetProperty("id")}}},"error":{"code":-32602,"message":"Unsupported mcpServers"}}"""],
            PromptCall => [Result(message, TurnEnd)],
            _ => Answer(message),
        });
        var request = CreateRequest(folder.Path, PermissionLevel.Full) with { SharedMemory = true, MemoryEndpoint = "http://127.0.0.1:4321/run", Instructions = context };
        var driver = new AcpDriver(AgentProducts.Find(kind), agent.Start);
        var result = await driver.RunAsync(_agent with { Kind = kind }, request, new RecordingSink(true), CancellationToken.None);
        await Assert.That(result).IsEqualTo(RunOutcome.Success);
        var calls = agent.Find(open);
        await Assert.That(calls[0].GetProperty(Parameters).GetProperty(servers)[0].GetProperty("url").GetString()).IsEqualTo(request.MemoryEndpoint);
        await Assert.That(calls[1].GetProperty(Parameters).GetProperty(servers).GetArrayLength()).IsEqualTo(0);
        await Assert.That(agent.Find(PromptCall)).HasSingleItem();
        await Assert.That(agent.Find(PromptCall)[0].GetRawText()).Contains(context);
    }

    /// <summary>Provider commands precede the orchestration instructions in a separate text block.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SlashCommandStartsFirstBlock()
    {
        using var folder = new TestFolder();
        var agent = new ScriptedAgent(static message => Answer(message));
        var request = CreateRequest(folder.Path, PermissionLevel.Full) with { ProviderCommand = "release-notes", Prompt = "/release-notes v1", Instructions = "Use local history." };
        _ = await new AcpDriver(_product, agent.Start).RunAsync(_agent, request, new RecordingSink(true), CancellationToken.None);
        var blocks = agent.Find(PromptCall)[0].GetProperty(Parameters).GetProperty("prompt");
        await Assert.That(blocks[0].GetProperty("text").GetString()).IsEqualTo(request.Prompt);
        await Assert.That(blocks[1].GetProperty("text").GetString()).IsEqualTo(ProviderIdentity.Combine(request.Instructions));
    }

    /// <summary>An edit elsewhere on the computer needs a person, even when edits in the project do not.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EditOutsideTheProjectIsAskedFor()
    {
        using var folder = new TestFolder();
        var agent = new ScriptedAgent(message => Answer(message, Path.Combine(folder.Path, "..", FileName)));
        var sink = new RecordingSink(false);
        _ = await new AcpDriver(_product, agent.Start).RunAsync(_agent, CreateRequest(folder.Path, PermissionLevel.AutoEdit), sink, CancellationToken.None);
        await Assert.That(sink.Questions).HasSingleItem();
        await Assert.That(sink.Answer.ToString()).Contains("no");
    }

    /// <summary>An agent that changes the project without asking is stopped, unless it need not ask.</summary>
    /// <param name="permission">The access.</param>
    /// <param name="reason">How the run ends.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(PermissionLevel.Supervised, RunFailure.Agent)]
    [Arguments(PermissionLevel.ReadOnly, RunFailure.Agent)]
    [Arguments(PermissionLevel.AutoEdit, RunFailure.None)]
    internal async Task UnaskedChangeEndsTheRun(PermissionLevel permission, RunFailure reason)
    {
        using var folder = new TestFolder();
        var file = JsonSerializer.Serialize(Path.Combine(folder.Path, FileName));
        var change = Update($$"""{"sessionUpdate":"tool_call","toolCallId":"t","title":"Write a.txt","kind":"edit","status":"completed","locations":[{"path":{{file}}}]}""");
        var agent = new ScriptedAgent(message => GetMethod(message) == PromptCall
            ? [change, Result(message, TurnEnd)]
            : Answer(message));
        var outcome = await new AcpDriver(_product, agent.Start).RunAsync(_agent, CreateRequest(folder.Path, permission), new RecordingSink(true), CancellationToken.None);
        await Assert.That(outcome.Reason).IsEqualTo(reason);
    }

    /// <summary>A person allows one change, not the next one the agent makes without asking.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AllowedChangeCountsOnce()
    {
        using var folder = new TestFolder();
        var file = Path.Combine(folder.Path, FileName);
        var done = Update("""{"sessionUpdate":"tool_call_update","toolCallId":"t","status":"completed"}""");
        var next = Update($$"""{"sessionUpdate":"tool_call","toolCallId":"u","title":"Write b.txt","kind":"edit","status":"completed","locations":[{"path":{{JsonSerializer.Serialize(file)}}}]}""");
        var agent = new ScriptedAgent(message => GetMethod(message).Length == 0 ? [done, next] : Answer(message, file));
        var sink = new RecordingSink(true);
        var outcome = await new AcpDriver(_product, agent.Start).RunAsync(_agent, CreateRequest(folder.Path, PermissionLevel.Supervised), sink, CancellationToken.None);
        await Assert.That(outcome.Reason).IsEqualTo(RunFailure.Agent);
        await Assert.That(outcome.Message).Contains("Write b.txt");
        await Assert.That(sink.Questions).HasSingleItem();
    }

    /// <summary>An agent that never lists commands is still described, and the connection works after the wait.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentWithoutCommandsIsDescribed()
    {
        var agent = new ScriptedAgent(static message => GetMethod(message) == "session/new" ? [Result(message, """{"sessionId":"s-1"}""")] : Answer(message));
        var driver = new AcpDriver(AgentProducts.Find(AgentKind.OpenCode), agent.Start) { CommandPatience = _short };
        var found = await driver.ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(found.Skills).IsEmpty();
        await Assert.That(agent.Find("session/delete")).HasSingleItem();
    }

    /// <summary>A conversation goes on, and what the agent repeats of it is not shown again.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ConversationContinues()
    {
        using var folder = new TestFolder();
        var agent = new ScriptedAgent(static message => GetMethod(message) switch
        {
            "session/load" => [Update("""{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"old"}}"""), Result(message, "{}")],
            PromptCall => [Update("""{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"new"}}"""), Result(message, TurnEnd)],
            _ => Answer(message),
        });
        var sink = new RecordingSink(true);
        var request = CreateRequest(folder.Path, PermissionLevel.Full) with { SessionId = "s-0" };
        _ = await new AcpDriver(_product, agent.Start).RunAsync(_agent, request, sink, CancellationToken.None);
        await Assert.That(sink.Answer.ToString()).IsEqualTo("new");
        await Assert.That(sink.SessionId).IsEqualTo("s-0");
    }

    /// <summary>A used up quota is reported as such, so that another node can take the work. Many agents say the reason only in the details of the error.</summary>
    /// <param name="error">The error.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"code":-32603,"message":"You have exceeded your premium request quota."}""")]
    [Arguments("""{"code":-32603,"message":"Internal error","data":{"details":"You have exceeded your premium request quota."}}""")]
    [Arguments("""{"code":-32603,"message":"Internal error","data":"You have exceeded your premium request quota."}""")]
    internal async Task LimitIsReported(string error)
    {
        using var folder = new TestFolder();
        var agent = new ScriptedAgent(message => GetMethod(message) == PromptCall ? [$$"""{"jsonrpc":"2.0","id":@turn,"error":{{error}}}"""] : Answer(message));
        var outcome = await new AcpDriver(_product, agent.Start).RunAsync(_agent, CreateRequest(folder.Path, PermissionLevel.Full), new RecordingSink(true), CancellationToken.None);
        await Assert.That(outcome.Reason).IsEqualTo(RunFailure.UsageLimit);
        await Assert.That(outcome.Message).Contains("premium request quota");
    }

    /// <summary>Copilot can let another model answer its questions. AgentGrid turns that off, unless the agent need not ask.</summary>
    /// <param name="permission">The access.</param>
    /// <param name="changes">How often it is turned off.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(PermissionLevel.Supervised, 1)]
    [Arguments(PermissionLevel.ReadOnly, 1)]
    [Arguments(PermissionLevel.Full, 0)]
    internal async Task AssistedApprovalIsTurnedOff(PermissionLevel permission, int changes)
    {
        const string Session = """
            {"sessionId":"s-1","configOptions":[{"id":"allow_all","category":"permissions","type":"select","currentValue":"auto","options":[
            {"value":"off","name":"Manual"},{"value":"auto","name":"Assisted"},{"value":"on","name":"Allow All"}]}]}
            """;
        using var folder = new TestFolder();
        var agent = new ScriptedAgent(static message => GetMethod(message) switch
        {
            "session/new" => [Result(message, Session)],
            PromptCall => [Result(message, TurnEnd)],
            _ => Answer(message),
        });
        var outcome = await new AcpDriver(_product, agent.Start).RunAsync(_agent, CreateRequest(folder.Path, permission), new RecordingSink(true), CancellationToken.None);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        var calls = Array.ConvertAll(agent.Find("session/set_config_option"), static call => call.GetProperty(Parameters));
        await Assert.That(calls.Length).IsEqualTo(changes);
        await Assert.That(Array.TrueForAll(calls, static call => call.GetProperty("configId").GetString() == "allow_all" && call.GetProperty("value").GetString() == "off")).IsTrue();
    }

    /// <summary>Reconnect negotiates a fresh scoped endpoint and never publishes replayed session output.</summary>
    /// <param name="reject">Whether the agent refuses native MCP during reconnect.</param>
    /// <param name="resume">Whether the agent supports resume rather than load.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    internal async Task MemoryReconnectRenegotiatesBeforePrompt(bool reject, bool resume)
    {
        var load = resume ? "session/resume" : "session/load";
        const string servers = "mcpServers";
        const string endpoint = "http://127.0.0.1:4321/fresh-run";
        var features = resume
            ? """{"protocolVersion":1,"agentCapabilities":{"sessionCapabilities":{"resume":{}},"mcpCapabilities":{"http":true}}}"""
            : """{"protocolVersion":1,"agentCapabilities":{"loadSession":true,"mcpCapabilities":{"http":true}}}""";
        using var folder = new TestFolder();
        var agent = new ScriptedAgent(message => GetMethod(message) switch
        {
            "initialize" => [Result(message, features)],
            var method when method == load && reject && message.GetProperty(Parameters).GetProperty(servers).GetArrayLength() > 0 =>
                [$$$"""{"jsonrpc":"2.0","id":{{{message.GetProperty("id")}}},"error":{"code":-32602,"message":"Unsupported mcpServers"}}"""],
            var method when method == load => [Update("""{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"replayed memory command"}}"""), Result(message, "{}")],
            PromptCall => [Result(message, TurnEnd)],
            _ => Answer(message),
        });
        var sink = new RecordingSink(true);
        var request = CreateRequest(folder.Path, PermissionLevel.Full) with { SessionId = "s-1", SharedMemory = true, MemoryEndpoint = endpoint };
        var result = await new AcpDriver(AgentProducts.Find(AgentKind.Other), agent.Start).RunAsync(_agent, request, sink, CancellationToken.None);
        await Assert.That(result).IsEqualTo(RunOutcome.Success);
        const int retries = 2;
        await Assert.That(agent.Find(load).Length).IsEqualTo(reject ? retries : 1);
        await Assert.That(agent.Find(load)[0].GetProperty(Parameters).GetProperty(servers)[0].GetProperty("url").GetString()).IsEqualTo(endpoint);
        await Assert.That(agent.Find(PromptCall)).HasSingleItem();
        await Assert.That(sink.Answer.Length).IsEqualTo(0);
        await Assert.That(sink.SessionId).IsEqualTo("s-1");
    }

    /// <summary>Creates a run.</summary>
    /// <param name="folder">The working folder.</param>
    /// <param name="permission">The access.</param>
    /// <returns>The run.</returns>
    private static RunRequest CreateRequest(string folder, PermissionLevel permission) =>
        new(Guid.NewGuid(), "id", "Copilot", string.Empty, string.Empty, permission, folder, string.Empty, "go", string.Empty, Guid.Empty, 0);

    /// <summary>Gets the call of a message.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The call, or an empty string for an answer.</returns>
    private static string GetMethod(JsonElement message) => message.TryGetProperty("method", out var method) ? method.GetString()! : string.Empty;

    /// <summary>Writes the answer to a call.</summary>
    /// <param name="message">The call.</param>
    /// <param name="result">The answer.</param>
    /// <returns>The line.</returns>
    private static string Result(JsonElement message, string result) => $$"""{"jsonrpc":"2.0","id":{{message.GetProperty("id")}},"result":{{result.ReplaceLineEndings(string.Empty)}}}""";

    /// <summary>Writes a report.</summary>
    /// <param name="update">The report.</param>
    /// <returns>The line.</returns>
    private static string Update(string update) => $$$"""{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"s-1","update":{{{update}}}}}""";

    /// <summary>Answers like an agent that asks before it edits a file.</summary>
    /// <param name="message">The message.</param>
    /// <param name="path">The file it edits.</param>
    /// <returns>The lines.</returns>
    private static IEnumerable<string> Answer(JsonElement message, string path = FileName) => GetMethod(message) switch
    {
        "initialize" => ["Welcome to the agent.", Result(message, Features)],
        "session/new" =>
        [
            Result(message, """{"sessionId":"s-1",""" + Options + "}"),
            Update("""{"sessionUpdate":"available_commands_update","availableCommands":[{"name":"release-notes","description":"Writes them"}]}"""),
        ],
        PromptCall =>
        [
            Update("""{"sessionUpdate":"agent_thought_chunk","content":{"type":"text","text":"Hm"}}"""),
            Update($$"""{"sessionUpdate":"tool_call","toolCallId":"t","title":"Write a.txt","kind":"edit","status":"pending","locations":[{"path":{{JsonSerializer.Serialize(path)}}}]}"""),
            Question.ReplaceLineEndings(string.Empty),
        ],
        "" => Decide(message),
        _ => [Result(message, "{}")],
    };

    /// <summary>Repeats the decision and ends the turn.</summary>
    /// <param name="message">The decision.</param>
    /// <returns>The lines.</returns>
    private static IEnumerable<string> Decide(JsonElement message)
    {
        var choice = message.GetProperty("result").GetProperty("outcome").GetProperty("optionId").GetString();
        yield return Update($$"""{"sessionUpdate":"tool_call_update","toolCallId":"t","status":"{{(choice == "yes" ? "completed" : "failed")}}"}""");
        yield return Update($$$"""{"sessionUpdate":"agent_message_chunk","content":{"type":"text","text":"Decision: \"{{{choice}}}\""}}""");
        yield return """{"jsonrpc":"2.0","id":@turn,"result":{"stopReason":"end_turn","usage":{"inputTokens":3,"outputTokens":4}}}""";
    }
}
