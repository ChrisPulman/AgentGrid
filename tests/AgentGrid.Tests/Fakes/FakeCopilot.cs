// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;

namespace AgentGrid.Tests.Fakes;

/// <summary>Stands in for GitHub Copilot. It speaks like the real one in its server mode, and with the protocol for editors.</summary>
internal sealed class FakeCopilot
{
    /// <summary>The credits of an account that can work. A real account has said so.</summary>
    internal const string Enough = """{"premium_interactions":{"entitlementRequests":20000,"usedRequests":10365,"remainingPercentage":48.175,"hasQuota":true}}""";

    /// <summary>The credits of an account that has none until the next month.</summary>
    internal const string UsedUp = """{"premium_interactions":{"remainingPercentage":0,"hasQuota":false,"resetDate":"2027-01-01T00:00:00.000Z"}}""";

    /// <summary>The credits of an account that has none and does not say for how long.</summary>
    internal const string Empty = """{"premium_interactions":{"remainingPercentage":0,"hasQuota":false}}""";

    /// <summary>When a used up account has credits again.</summary>
    internal const long Reset = 1_798_761_600;

    /// <summary>The variable with the folder of the settings.</summary>
    internal const string HomeVariable = "COPILOT_HOME";

    /// <summary>The first argument of the server mode.</summary>
    internal const string ServerArgument = "--headless";

    /// <summary>The call that sends a prompt.</summary>
    internal const string PromptCall = "session/prompt";

    /// <summary>The end of a turn that Copilot calls a success.</summary>
    internal const string TurnEnd = """{"jsonrpc":"2.0","id":@turn,"result":{"stopReason":"end_turn"}}""";

    /// <summary>The models of the server mode. Two of them need a consent on GitHub first.</summary>
    private const string ServerModels = """
        {"models":[
        {"id":"auto","name":"Auto","capabilities":{},"billing":{}},
        {"id":"sol","name":"Sol","policy":{"state":"enabled","terms":"-"},"supportedReasoningEfforts":["low","medium","high","max"],"defaultReasoningEffort":"medium",
        "modelPickerCategory":"powerful","modelPickerPriceCategory":"very_high"},
        {"id":"haiku","name":"","policy":{"state":"enabled","terms":"-"},"supportedReasoningEfforts":null,"modelPickerCategory":"lightweight"},
        {"id":"sol","name":"Sol again"},
        {"id":"early","name":"Early","policy":{"state":"disabled","terms":""},"supportedReasoningEfforts":["low"]},
        {"id":"new","name":"New","policy":{"state":"unconfigured","terms":""}}]}
        """;

    /// <summary>The skills of the server mode.</summary>
    private const string ServerSkills = """
        {"skills":[
        {"name":"release-notes","description":"Writes them","source":"personal-copilot","userInvocable":true,"enabled":true},
        {"name":"customize","description":"Belongs to Copilot","source":"builtin","enabled":true},
        {"name":"switched-off","description":"Not in use","source":"project","enabled":false}]}
        """;

    /// <summary>The settings of a conversation.</summary>
    private const string Conversation = """
        {"sessionId":"s-1","configOptions":[
        {"id":"model","category":"model","type":"select","currentValue":"sol","options":[{"value":"auto","name":"Auto","_meta":null},
        {"value":"sol","name":"Sol","_meta":{"copilotEnablement":"enabled"}},{"value":"early","name":"Early","_meta":{"copilotEnablement":"required"}}]},
        {"id":"reasoning_effort","category":"thought_level","type":"select","currentValue":"medium","options":[{"value":"low","name":"low"},{"value":"medium","name":"medium"}]}]}
        """;

    /// <summary>The commands of a conversation, which are no skills.</summary>
    private const string Commands = """
        {"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"s-1","update":{"sessionUpdate":"available_commands_update","availableCommands":[{"name":"compact","description":"-"}]}}}
        """;

    /// <summary>The variables that make Copilot use another provider. They are empty here, no matter what the computer of the tests has.</summary>
    private static readonly string[] _providers = ["COPILOT_PROVIDER_BASE_URL", "COPILOT_OFFLINE", "COPILOT_PROVIDERS_CONFIG"];

    /// <summary>Initializes a new instance of the <see cref="FakeCopilot"/> class.</summary>
    public FakeCopilot() => Agent = new(Answer);

    /// <summary>Gets the program.</summary>
    public ScriptedAgent Agent { get; }

    /// <summary>Gets what the server mode says about the usage.</summary>
    public string Quotas { get; init; } = Enough;

    /// <summary>Gets the name of the plan.</summary>
    public string Plan { get; init; } = "individual";

    /// <summary>Gets the call of the server mode that fails, or an empty string.</summary>
    public string BrokenCall { get; init; } = string.Empty;

    /// <summary>Gets what Copilot reports after a prompt.</summary>
    public string[] Turn { get; init; } = [TurnEnd];

    /// <summary>Gets what Copilot reports while it repeats an old conversation.</summary>
    public string[] Past { get; init; } = [];

    /// <summary>Describes how to start Copilot. Its settings are never those of the user who runs the tests.</summary>
    /// <param name="home">The folder of its settings.</param>
    /// <returns>The agent.</returns>
    internal static AgentSpec Describe(string home)
    {
        var environment = new Dictionary<string, string> { [HomeVariable] = home };
        foreach (var name in _providers)
        {
            environment[name] = string.Empty;
        }

        return new("id", AgentKind.Copilot, "Copilot", "copilot", environment);
    }

    /// <summary>Gets the call of a message.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The call, or an empty string for an answer.</returns>
    internal static string GetMethod(JsonElement message) => message.TryGetProperty("method", out var method) ? method.GetString()! : string.Empty;

    /// <summary>Writes the answer to a call.</summary>
    /// <param name="message">The call.</param>
    /// <param name="result">The answer.</param>
    /// <returns>The message.</returns>
    internal static string Result(JsonElement message, string result) =>
        $$"""{"jsonrpc":"2.0","id":{{message.GetProperty("id")}},"result":{{result.ReplaceLineEndings(string.Empty)}}}""";

    /// <summary>Writes an event of a conversation.</summary>
    /// <param name="type">The kind of event.</param>
    /// <param name="data">What it says.</param>
    /// <param name="more">More members, which begin with a comma.</param>
    /// <returns>The message.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Event(string type, string data, string more = "") =>
        $$$"""{"jsonrpc":"2.0","method":"github.com/copilot/sessionEvent","params":{"sessionId":"s-1","type":"{{{type}}}","data":{{{data}}}{{{more}}}}}""";

    /// <summary>Writes the event of an error.</summary>
    /// <param name="code">Copilot's name for the problem.</param>
    /// <param name="message">What it says.</param>
    /// <param name="more">More members, which begin with a comma.</param>
    /// <returns>The message.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Error(string code, string message, string more = "") =>
        Event("session.error", $$"""{"errorType":"quota","errorCode":"{{code}}","message":"{{message}}","statusCode":402}""", more);

    /// <summary>Writes a part of the answer.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The message.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Say(string text) =>
        $$$$"""{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"s-1","update":{"content":{"type":"text","text":"{{{{text}}}}"},"sessionUpdate":"agent_message_chunk"}}}""";

    /// <summary>Writes an error in place of an answer.</summary>
    /// <param name="message">The call.</param>
    /// <returns>The message.</returns>
    private static string Refuse(JsonElement message) => $$$"""{"jsonrpc":"2.0","id":{{{message.GetProperty("id")}}},"error":{"code":-32603,"message":"fetch failed"}}""";

    /// <summary>Answers a message.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The answers.</returns>
    private string[] Answer(JsonElement message)
    {
        var method = GetMethod(message);
        return method == BrokenCall ? [Refuse(message)] : method switch
        {
            "connect" => [Event("session.start", "{}"), Result(message, """{"ok":true,"protocolVersion":3,"version":"1.2.3"}""")],
            "account.getQuota" => [Result(message, $$"""{"quotaSnapshots":{{Quotas}}}""")],
            "account.getCurrentAuth" => [Result(message, $$$"""{"authInfo":{"copilotUser":{"copilot_plan":"{{{Plan}}}"},"type":"user","login":"someone"}}""")],
            "models.list" => [Result(message, ServerModels)],
            "skills.discover" => [Result(message, ServerSkills)],
            "initialize" => [Result(message, """{"protocolVersion":1,"agentInfo":{"version":"1.2.3"},"agentCapabilities":{"loadSession":true,"sessionCapabilities":{"delete":{}}}}""")],
            "session/new" => [Result(message, Conversation), Commands],
            "session/load" => [.. Past, Result(message, Conversation)],
            PromptCall => Turn,
            _ => [Result(message, "{}")],
        };
    }
}
