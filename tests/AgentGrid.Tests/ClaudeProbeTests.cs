// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests what is found out about an installed Claude Code. The lists are what two real versions say.</summary>
internal sealed class ClaudeProbeTests
{
    /// <summary>The models of an older version, which has a second name for a model at another place of the list.</summary>
    private const string OlderList = """
        default | claude-opus-5-5 | Default (recommended) | Opus 5.5 · Best for everyday, complex tasks | low medium high xhigh max | medium | true
        claude-fable-5-2 | claude-fable-5-2 | Fable 5.2 | Most capable for your hardest and longest-running tasks | low medium high xhigh max | medium | true
        haiku | claude-haiku-5-5 | Haiku 5.5 | Fastest for quick answers | low medium high xhigh max | medium | true
        opus | claude-opus-5-5 | Opus 5.5 | Best for everyday, complex tasks | low medium high xhigh max | medium | true
        fable | claude-fable-5-1 | Fable 5.1 | Most capable for your hardest and longest-running tasks | low medium high xhigh max | high | true
        claude-haiku-4-5-20251001 | claude-haiku-4-5-20251001 | Haiku 4.5 | Fastest for quick answers |  |  | false
        claude-opus-4-7 | claude-opus-4-7 | Opus 4.7 | Best for everyday, complex tasks | low medium high xhigh max | xhigh | true
        claude-opus-4-6 | claude-opus-4-6 | Opus 4.6 | Best for everyday, complex tasks | low medium high max | high | false
        """;

    /// <summary>The models of a newer version.</summary>
    private const string NewerList = """
        default | claude-opus-5-6 | Default (recommended) | Opus 5.6 · For complex work and everyday tasks | low medium high xhigh max | medium | true
        opus | claude-opus-5-6 | Opus 5.6 | For complex work and everyday tasks | low medium high xhigh max | medium | true
        fable | claude-fable-5-2 | Fable 5.2 | For your toughest challenges | low medium high xhigh max | medium | true
        sonnet | claude-sonnet-5-6 | Sonnet 5.6 | Most efficient for simpler tasks | low medium high xhigh max | medium | true
        haiku | claude-haiku-5-5 | Haiku 5.5 | Fastest for quick answers | low medium high xhigh max | medium | true
        claude-opus-5-5 | claude-opus-5-5 | Opus 5.5 | For complex work and everyday tasks | low medium high xhigh max | medium | true
        claude-haiku-4-5-20251001 | claude-haiku-4-5-20251001 | Haiku 4.5 | Fastest for quick answers |  |  | false
        claude-opus-4-6 | claude-opus-4-6 | Opus 4.6 | For complex work and everyday tasks | low medium high max | high | false
        """;

    /// <summary>A model that the agent chooses by itself and that has no other name in the list.</summary>
    private const string Alone = "default | claude-next | Default (recommended) | The next one | low high | high | true";

    /// <summary>The name of the entry for the choice of the agent itself.</summary>
    private const string DefaultId = "default";

    /// <summary>The short name of a model.</summary>
    private const string Opus = "opus";

    /// <summary>The exact name of a model.</summary>
    private const string OpusId = "claude-opus-5-6";

    /// <summary>How long a test waits for an agent that says nothing.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(0.2);

    /// <summary>Every model is listed with everything the agent says about it, and the one of the user is marked.</summary>
    /// <param name="table">The models.</param>
    /// <param name="own">The exact name of the model in the settings of the user.</param>
    /// <param name="expected">The identifier of that model.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(OlderList, "claude-opus-5-5", Opus)]
    [Arguments(OlderList, "claude-opus-4-6", "claude-opus-4-6")]
    [Arguments(NewerList, OpusId, Opus)]
    [Arguments(NewerList, "claude-haiku-4-5-20251001", "claude-haiku-4-5-20251001")]
    internal async Task EveryModelIsListed(string table, string own, string expected)
    {
        var models = ClaudeAnswers.Read(table);
        var found = await ProbeAsync(new(own, models));
        await Assert.That(found.Problem).IsEmpty();

        // The first entry is another name for one of the others.
        await Assert.That(Describe(found.Models)).IsEqualTo(Describe(Array.ConvertAll(models[1..], model => model with { IsDefault = model.Id == expected })));
    }

    /// <summary>The entry for the choice of the agent stays when no other one has its model.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OnlyNameOfAModelStays()
    {
        var models = ClaudeAnswers.Read($"{Alone}\n{NewerList.ReplaceLineEndings("\n").Split('\n')[1]}");
        var found = await ProbeAsync(new("claude-next", models));
        await Assert.That(Array.ConvertAll(found.Models, static model => model.Id)).IsEquivalentTo([DefaultId, Opus]);
        await Assert.That(found.Models[0].IsDefault).IsTrue();
        await Assert.That(found.Models[0].DefaultEffort).IsEqualTo("high");
        await Assert.That(found.Models[1].IsDefault).IsFalse();
    }

    /// <summary>Only one model is the user's own, also when the agent does not let AgentGrid look at the others.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OnlyOneModelIsTheOwnOne()
    {
        var models = ClaudeAnswers.Read($"{Alone}\n{NewerList.ReplaceLineEndings("\n").Split('\n')[1]}");
        var found = await ProbeAsync(new(OpusId, models) { Refused = DefaultId });
        await Assert.That(Array.ConvertAll(Array.FindAll(found.Models, static model => model.IsDefault), static model => model.Id)).IsEquivalentTo([Opus]);
    }

    /// <summary>A model that the agent does not accept gets no details, because the answer is about another one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefusedModelHasNoDetails()
    {
        var found = await ProbeAsync(new(OpusId, ClaudeAnswers.Read(NewerList)) { Refused = "fable" });
        var refused = Array.Find(found.Models, static model => model.Id == "fable")!;
        await Assert.That(refused.DefaultEffort).IsEmpty();
        await Assert.That(refused.HasUltracode).IsFalse();
        await Assert.That(refused.Efforts).Contains("max");
        await Assert.That(Array.Find(found.Models, static model => model.Id == "sonnet")!.HasUltracode).IsTrue();
    }

    /// <summary>A version that does not know the question about the settings still gives its list, and is asked only once.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OlderVersionGivesTheList()
    {
        var models = ClaudeAnswers.Read(OlderList);
        var answers = new ClaudeAnswers(string.Empty, models) { Answers = 0 };
        var found = await ProbeAsync(answers);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(found.Models.Length).IsEqualTo(models.Length - 1);
        await Assert.That(answers.Questions).IsEqualTo(1);
        await Assert.That(found.IsPartial).IsFalse();
    }

    /// <summary>What the agent has said stays when it does not say more. Its first answer already names the model of the user.</summary>
    /// <param name="count">The number of answers.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(1)]
    [Arguments(2)]
    internal async Task FirstAnswersStay(int count)
    {
        var found = await ProbeAsync(new("claude-sonnet-5-6", ClaudeAnswers.Read(NewerList)) { Answers = count });
        await Assert.That(Array.Find(found.Models, static model => model.IsDefault)?.Id).IsEqualTo("sonnet");
        await Assert.That(found.Models[0].HasUltracode).IsEqualTo(count > 1);
        await Assert.That(found.Models[1].HasUltracode).IsFalse();
    }

    /// <summary>A version that says nothing about the settings gives its list after a short wait.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SilentVersionGivesTheList()
    {
        var models = ClaudeAnswers.Read(NewerList);
        var agent = new ScriptedAgent(new ClaudeAnswers(OpusId, models) { Answers = 0, IsSilent = true }.Answer);
        await using var process = agent.Start(Create(string.Empty), string.Empty, []);
        var found = await new ClaudeProbe(process) { DetailPatience = _patience }.ReadAsync(Create(string.Empty), string.Empty, CancellationToken.None);
        await Assert.That(found!.Models.Length).IsEqualTo(models.Length - 1);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(found.IsPartial).IsTrue();
    }

    /// <summary>A user who is not signed in is told what to do.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingSignInIsExplained()
    {
        var found = await ProbeAsync(new(OpusId, ClaudeAnswers.Read(NewerList)) { TokenSource = "none" });
        await Assert.That(found.Problem).Contains("claude auth login");
    }

    /// <summary>An agent that refuses the first question cannot be used, and says why.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefusalIsAProblem()
    {
        var found = await AskAsync(static message => message.GetProperty("request").GetProperty("subtype").GetString() == "initialize"
            ? ["""{"type":"control_response","response":{"subtype":"error","request_id":"agentgrid-init","error":"Not now"}}"""]
            : []);
        await Assert.That(found.Problem).IsEqualTo("Not now");
        await Assert.That(found.Models).IsEmpty();
    }

    /// <summary>Notes for people and other messages between the answers do no harm.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NotesAreSkipped()
    {
        var answers = new ClaudeAnswers(OpusId, ClaudeAnswers.Read(NewerList));
        var found = await AskAsync(message => ["A new version is available.", string.Empty, """{"type":"system","subtype":"status"}""", .. answers.Answer(message)]);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(found.Models[0].IsDefault).IsTrue();
    }

    /// <summary>An agent that stops at once is listed with its problem.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EndOfTheAgentIsAProblem()
    {
        using var folder = new TestFolder();
        var found = await new ClaudeDriver(static (_, _, _) => new(Stream.Null, Stream.Null)).ProbeAsync(Create(folder.Path), CancellationToken.None);
        await Assert.That(found.Problem).IsNotEmpty();
        await Assert.That(found.IsUsable).IsFalse();
    }

    /// <summary>The probe starts no hooks, reads the skills and names the servers in the settings of the user.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SkillsAndServersAreRead()
    {
        using var folder = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(folder.Path, ".claude.json"), """{"mcpServers":{"files":{"command":"x"},"off":{"enabled":false}}}""");
        const string Reply = """
            {"type":"control_response","response":{"subtype":"success","request_id":"agentgrid-init","response":{"commands":[{"name":"clear","builtin":true},{"name":"fix-tests","description":"Fixes"}],"models":[]}}}
            """;
        var agent = new ScriptedAgent(static message => message.GetProperty("request").GetProperty("subtype").GetString() == "initialize"
            ? [Reply]
            : new ClaudeAnswers(string.Empty, []) { Answers = 0 }.Answer(message));
        var found = await new ClaudeDriver(agent.Start).ProbeAsync(Create(folder.Path), CancellationToken.None);
        await Assert.That(found.Servers).IsEquivalentTo(["files"]);
        await Assert.That(Array.ConvertAll(found.Skills, static skill => skill.Name)).IsEquivalentTo(["fix-tests"]);
        await Assert.That(agent.Arguments).Contains("""{"disableAllHooks":true}""").And.Contains("--no-session-persistence");
    }

    /// <summary>Asks a pretend agent.</summary>
    /// <param name="answers">What it says.</param>
    /// <returns>What was found.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<AgentInstallation> ProbeAsync(ClaudeAnswers answers) => AskAsync(answers.Answer);

    /// <summary>Asks a pretend agent.</summary>
    /// <param name="script">Gets the answers to a message.</param>
    /// <returns>What was found.</returns>
    private static async Task<AgentInstallation> AskAsync(Func<JsonElement, IEnumerable<string>> script)
    {
        using var folder = new TestFolder();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        return await new ClaudeDriver(new ScriptedAgent(script).Start).ProbeAsync(Create(folder.Path), deadline.Token);
    }

    /// <summary>Describes an agent whose settings are in a folder of the test.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The agent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static AgentSpec Create(string folder) => new("id", AgentKind.Claude, "Claude", "claude", new Dictionary<string, string> { ["CLAUDE_CONFIG_DIR"] = folder });

    /// <summary>Writes models as text, so that lists can be compared.</summary>
    /// <param name="models">The models.</param>
    /// <returns>The text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Describe(ModelInfo[] models) => string.Join('\n', Array.ConvertAll(models, static model =>
        $"{model.Id}|{model.FullId}|{model.Name}|{model.Description}|{string.Join(' ', model.Efforts)}|{model.DefaultEffort}|{model.HasUltracode}|{model.IsDefault}"));
}
