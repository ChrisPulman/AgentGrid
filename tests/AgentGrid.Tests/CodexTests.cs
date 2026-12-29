// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests Codex.</summary>
internal sealed class CodexTests
{
    /// <summary>The provider notification carrying cumulative token counts.</summary>
    private const string UsageUpdated = "thread/tokenUsage/updated";

    /// <summary>The conversation of a helper.</summary>
    private const string Helper = "helper";

    /// <summary>The member with the parameters of a call.</summary>
    private const string Parameters = "params";

    /// <summary>The call that lists models.</summary>
    private const string ModelList = "model/list";

    /// <summary>The call that reads the settings.</summary>
    private const string Settings = "config/read";

    /// <summary>The call that begins a conversation.</summary>
    private const string Begin = "thread/start";

    /// <summary>The call that goes on with a conversation.</summary>
    private const string Resume = "thread/resume";

    /// <summary>The call that starts the work.</summary>
    private const string Work = "turn/start";

    /// <summary>What Codex reports when somebody has to allow a command.</summary>
    private const string CommandQuestion = "item/commandExecution/requestApproval";

    /// <summary>Settings of an owner who has chosen a model and an effort.</summary>
    private const string OwnSettings = """{"model":"own","model_reasoning_effort":"high","mcp_servers":{"docs":{},"off":{"enabled":false}}}""";

    /// <summary>The member with the model.</summary>
    private const string Model = "model";

    /// <summary>The member with the effort.</summary>
    private const string Effort = "effort";

    /// <summary>What the title of a question about a command is.</summary>
    private const string Command = "Command";

    /// <summary>A command that needs somebody's word.</summary>
    private const string Listing = "\"command\":\"ls\"";

    /// <summary>What the user reads about an agent that has ended by itself.</summary>
    private const string Stopped = "stopped";

    /// <summary>What went wrong in a sample.</summary>
    private const string Breakdown = "It broke.";

    /// <summary>The state of a finished turn.</summary>
    private const string Done = "completed";

    /// <summary>How many models are in one part of the list.</summary>
    private const int PageSize = 2;

    /// <summary>The most parts of a list that are read.</summary>
    private const int MaxPages = 50;

    /// <summary>When the account of a sample has usage again.</summary>
    private const long Reset = 1_900_000_000;

    /// <summary>A time that a silent helper uses up at once.</summary>
    private static readonly TimeSpan _short = TimeSpan.FromMilliseconds(20);

    /// <summary>The agent under test. Its version comes from a program that every build server has.</summary>
    private static readonly AgentSpec _agent = new("id", AgentKind.Codex, "Codex", "git", new Dictionary<string, string>());

    /// <summary>All parts of the list of models are read, and the owner's settings decide what is used by itself.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentIsDescribed()
    {
        var agent = new ScriptedAgent(new CodexScript { PageSize = PageSize, Config = OwnSettings }.Answer);
        var found = await new CodexDriver(agent.Start).ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(found.Version).IsNotEmpty();
        await Assert.That(Describe(found.Models)).IsEqualTo("big False high low+medium+high; small False low low+medium; own True high low+medium+high");
        await Assert.That(agent.Find(ModelList).Length).IsEqualTo(PageSize);
        await Assert.That(ReadText(agent.Find(ModelList)[1], "cursor")).IsEqualTo("2");
        await Assert.That(found.Skills[0].Name).IsEqualTo("fix-tests");
        await Assert.That(found.Servers).IsEquivalentTo(["docs"]);
        await Assert.That(agent.Arguments).IsEqualTo("app-server");
    }

    /// <summary>Hidden models stay hidden, except for the one that the owner uses. Without a choice, Codex's own default counts.</summary>
    /// <param name="config">The owner's settings.</param>
    /// <param name="expected">The models.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{}", "big True medium; small False low; own False low")]
    [Arguments("""{"model":null,"model_reasoning_effort":"medium"}""", "big True medium; small False medium; own False medium")]
    [Arguments("""{"model":"reserve"}""", "big False medium; small False low; reserve True low; own False low")]
    [Arguments("""{"model":"reserve","model_reasoning_effort":"high"}""", "big False high; small False low; reserve True high; own False high")]
    [Arguments("""{"model":"unlisted"}""", "big False medium; small False low; own False low")]
    internal async Task OwnModelIsMarked(string config, string expected)
    {
        var agent = new ScriptedAgent(new CodexScript { Config = config }.Answer);
        var found = await new CodexDriver(agent.Start).ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(string.Join("; ", Array.ConvertAll(found.Models, static model => $"{model.Id} {model.IsDefault} {model.DefaultEffort}"))).IsEqualTo(expected);
    }

    /// <summary>A list of models that never ends does not keep the agent from being used.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EndlessListIsLeft()
    {
        var agent = new ScriptedAgent(new CodexScript { PageSize = 1, IsEndless = true, Config = OwnSettings }.Answer);
        var found = await new CodexDriver(agent.Start).ProbeAsync(_agent, CancellationToken.None).WaitAsync(Wait.Patience);
        await Assert.That(found.Models).HasSingleItem();
        await Assert.That(found.Servers).HasSingleItem();
        await Assert.That(agent.Find(ModelList).Length).IsEqualTo(MaxPages);
    }

    /// <summary>The same answers that name the models say whether the account can be used.</summary>
    /// <param name="limits">What is left of the usage.</param>
    /// <param name="state">The state of the account.</param>
    /// <param name="resetsAt">When the account has usage again.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"rateLimits":{"primary":{"usedPercent":40,"resetsAt":1900000000}},"ordinaryUsageAllowed":true}""", AccountState.Ready, 0)]
    [Arguments("""{"rateLimits":{"primary":{"usedPercent":100,"resetsAt":1900000000}},"ordinaryUsageAllowed":false}""", AccountState.UsedUp, Reset)]
    [Arguments("""{"rateLimits":{"rateLimitReachedType":"workspace_owner_credits_depleted"}}""", AccountState.NoCredits, 0)]
    internal async Task AccountIsRead(string limits, AccountState state, long resetsAt)
    {
        var script = new CodexScript { Limits = limits };
        var agent = new ScriptedAgent(script.Answer);
        var found = await new CodexDriver(agent.Start).ProbeAsync(_agent, CancellationToken.None);
        var until = resetsAt == 0 ? default : DateTimeOffset.FromUnixTimeSeconds(resetsAt);
        await Assert.That(found.Account).IsEqualTo(state);
        await Assert.That(found.LimitedUntil).IsEqualTo(until);
        await Assert.That(found.Models).IsNotEmpty();
        await Assert.That(agent.Find("initialize")).HasSingleItem();

        var check = new ScriptedAgent(script.Answer);
        var report = await new CodexDriver(check.Start).CheckAccountAsync(_agent, CancellationToken.None);
        await Assert.That(report with { Usage = null }).IsEqualTo(new(state, resetsAt));
        await Assert.That(found.Usage).IsEquivalentTo(report.Usage!);
        var calls = Array.ConvertAll(check.Received.ToArray(), static message => message.GetProperty("method").GetString());
        await Assert.That(string.Join(' ', calls)).IsEqualTo("initialize initialized account/rateLimits/read");
    }

    /// <summary>An account with a key has no limits to read, and an old version does not know every question. Both can still be used.</summary>
    /// <param name="broken">The call that fails.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("account/rateLimits/read")]
    [Arguments("skills/list")]
    [Arguments(Settings)]
    [Arguments(ModelList)]
    internal async Task MissingAnswerIsNoProblem(string broken)
    {
        var agent = new ScriptedAgent(new CodexScript { Broken = broken }.Answer);
        var found = await new CodexDriver(agent.Start).ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(found.Account).IsEqualTo(AccountState.Unknown);
        await Assert.That(found.Models.Length == 0).IsEqualTo(broken == ModelList);
    }

    /// <summary>An agent without an account says how to sign in, and one that has stopped is explained.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ProblemsAreNamed()
    {
        var agent = new ScriptedAgent(new CodexScript { Account = """{"account":null,"requiresOpenaiAuth":true}""" }.Answer);
        var found = await new CodexDriver(agent.Start).ProbeAsync(_agent, CancellationToken.None);
        await Assert.That(found.Problem).Contains("codex login");

        var stopped = new CodexDriver(static (_, _, _) => new(Stream.Null, Stream.Null));
        await Assert.That((await stopped.ProbeAsync(_agent, CancellationToken.None)).Problem).Contains(Stopped);
        await Assert.That(await stopped.CheckAccountAsync(_agent, CancellationToken.None)).IsEqualTo(default);
        await Assert.That((await stopped.RunAsync(_agent, CreateRequest(), new RecordingSink(true), CancellationToken.None)).Message).Contains(Stopped);
    }

    /// <summary>A run tells Codex its model, effort, instructions, files and access. What the user leaves open is left to Codex.</summary>
    /// <param name="permission">The access.</param>
    /// <param name="approval">When Codex asks.</param>
    /// <param name="sandbox">What Codex can write.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(PermissionLevel.ReadOnly, "never", "read-only")]
    [Arguments(PermissionLevel.Supervised, "on-request", "read-only")]
    [Arguments(PermissionLevel.AutoEdit, "on-request", "workspace-write")]
    [Arguments(PermissionLevel.Full, "never", "danger-full-access")]
    internal async Task RequestIsPassedOn(PermissionLevel permission, string approval, string sandbox)
    {
        var request = CreateRequest() with { Permission = permission };
        var (agent, outcome) = await RunAsync(new() { Turn = [Start(), End()] }, request);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        var thread = agent.Find(Begin)[0];
        await Assert.That(ReadText(thread, "approvalPolicy")).IsEqualTo(approval);
        await Assert.That(ReadText(thread, nameof(sandbox))).IsEqualTo(sandbox);
        await Assert.That(ReadText(thread, "cwd")).IsEqualTo(request.WorkingDirectory);
        await Assert.That(ReadText(thread, Model)).IsEmpty();
        await Assert.That(ReadText(agent.Find(Work)[0], Effort)).IsEmpty();
        await Assert.That(agent.Find(ModelList)).IsEmpty();

        request = request with
        {
            Model = "small",
            Effort = "low",
            Instructions = "Be brief.",
            Attachments = [new(string.Empty, "a.txt", "text/plain", 1), new(string.Empty, "b.png", "image/png", 1)],
            Files = ["a.txt", "b.png"],
        };
        (agent, _) = await RunAsync(new() { Turn = [Start(), End()] }, request);
        thread = agent.Find(Begin)[0];
        await Assert.That(ReadText(thread, Model)).IsEqualTo("small");
        await Assert.That(ReadText(thread, "developerInstructions")).IsEqualTo(ProviderIdentity.Combine("Be brief."));
        var turn = agent.Find(Work)[0];
        await Assert.That(ReadText(turn, "threadId")).IsEqualTo(CodexScript.Main);
        await Assert.That(ReadText(turn, Effort)).IsEqualTo("low");
        await Assert.That(turn.GetProperty(Parameters).GetProperty("input").GetRawText()).IsEqualTo("""[{"type":"text","text":"go"},{"type":"localImage","path":"b.png"}]""");
    }

    /// <summary>The compaction RPC must be matched to the completed item and turn.</summary>
    /// <param name="itemTurn">Turn with the compaction event.</param>
    /// <param name="expected">Expected outcome.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("t", RunFailure.None)]
    [Arguments("unrelated", RunFailure.Agent)]
    internal async Task CommandCompactionMatchesTurn(string itemTurn, RunFailure expected)
    {
        var item = Note("item/completed", $$$"""{"threadId":"main","turnId":"{{{itemTurn}}}","item":{"type":"contextCompaction"}}""");
        var request = CreateRequest() with { SessionId = CodexScript.Main, ProviderCommand = CodexCompaction.Name, Prompt = "/compact" };
        var (agent, outcome) = await RunAsync(new() { Turn = [Start(), item, End()] }, request);
        await Assert.That(outcome.Reason).IsEqualTo(expected);
        await Assert.That(agent.Find("thread/compact/start")).HasSingleItem();
        await Assert.That(agent.Find(Work)).IsEmpty();
    }

    /// <summary>Skill input uses a path resolved on the provider in the selected project.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CommandUsesNativeSkill()
    {
        const string Skill = "fix-tests";
        var request = CreateRequest() with { ProviderCommand = Skill, Prompt = "/fix-tests parser" };
        var (agent, outcome) = await RunAsync(new() { Turn = [Start(), End()] }, request);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        var folder = agent.Find("skills/list")[0].GetProperty(Parameters).GetProperty("cwds")[0].GetString();
        await Assert.That(folder).IsEqualTo(Path.GetFullPath(request.WorkingDirectory));
        var input = agent.Find(Work)[0].GetProperty(Parameters).GetProperty("input");
        await Assert.That(input[1].GetProperty("type").GetString()).IsEqualTo("skill");
        await Assert.That(input[1].GetProperty("name").GetString()).IsEqualTo(Skill);
        await Assert.That(input[1].GetProperty("path").GetString()).IsEqualTo("/skills/repair/SKILL.md");
    }

    /// <summary>An unavailable command never becomes a plain chat message.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingSkillStopsBeforeOpening()
    {
        var (agent, outcome) = await RunAsync(new(), CreateRequest() with { ProviderCommand = "missing" });
        await Assert.That(outcome.Reason).IsEqualTo(RunFailure.Agent);
        await Assert.That(agent.Find(Begin)).IsEmpty();
        await Assert.That(agent.Find(Work)).IsEmpty();
    }

    /// <summary>A conversation that goes on gets the owner's model and effort in so many words. Codex would keep those of the last turn.</summary>
    /// <param name="config">The owner's settings.</param>
    /// <param name="model">The model of the run.</param>
    /// <param name="effort">The effort of the run.</param>
    /// <param name="expected">The model and the effort that Codex hears.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(OwnSettings, "", "", "own high")]
    [Arguments(OwnSettings, "", "low", "own low")]
    [Arguments(OwnSettings, "small", "", "small low")]
    [Arguments(OwnSettings, "elsewhere", "", "elsewhere high")]
    [Arguments("{}", "", "", "big medium")]
    [Arguments("""{"model":"reserve"}""", "", "", "reserve low")]
    [Arguments("""{"model":"local","model_reasoning_effort":"low"}""", "", "", "local low")]
    [Arguments("""{"model":"local"}""", "", "", "local ")]
    internal async Task OldChoiceDoesNotStick(string config, string model, string effort, string expected)
    {
        var request = CreateRequest() with { SessionId = CodexScript.Main, Model = model, Effort = effort };
        var (agent, outcome) = await RunAsync(new() { Config = config, PageSize = PageSize, Turn = [Start(), End()] }, request);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        var thread = agent.Find(Resume)[0];
        await Assert.That($"{ReadText(thread, Model)} {ReadText(agent.Find(Work)[0], Effort)}").IsEqualTo(expected);
        await Assert.That(ReadText(thread, "threadId")).IsEqualTo(CodexScript.Main);
        await Assert.That(thread.GetProperty(Parameters).GetProperty("excludeTurns").GetBoolean()).IsTrue();
        await Assert.That(ReadText(agent.Find(Settings)[0], "cwd")).IsEqualTo(Path.GetFullPath(request.WorkingDirectory));
        await Assert.That(agent.Find(Begin)).IsEmpty();
    }

    /// <summary>Nothing has to be asked when the user has chosen both.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FullChoiceNeedsNoQuestions()
    {
        var request = CreateRequest() with { SessionId = CodexScript.Main, Model = "big", Effort = "low" };
        var (agent, _) = await RunAsync(new() { Turn = [Start(), End()] }, request);
        await Assert.That(agent.Find(Settings)).IsEmpty();
        await Assert.That(agent.Find(ModelList)).IsEmpty();
        await Assert.That(ReadText(agent.Find(Resume)[0], Model)).IsEqualTo("big");
    }

    /// <summary>When the agent stops before the conversation goes on, the user hears that and not that a pipe is closed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StopBeforeTheWorkIsExplained()
    {
        await using var input = new MemoryStream();
        var driver = new CodexDriver((_, _, _) => new(input, Stream.Null));
        var outcome = await driver.RunAsync(_agent, CreateRequest() with { SessionId = CodexScript.Main }, new RecordingSink(true), CancellationToken.None);
        await Assert.That(outcome.Reason).IsEqualTo(RunFailure.Agent);
        await Assert.That(outcome.Message).Contains(Stopped);
        await Assert.That(Encoding.UTF8.GetString(input.ToArray())).Contains(ModelList).And.DoesNotContain(Resume);
    }

    /// <summary>The end of a helper is not the end of the run, and its words are not the answer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HelperDoesNotEndTheRun()
    {
        var sink = new RecordingSink(true);
        string[] turn = [Start(), Start(Helper), Say("h", "Secret", Helper), End(Helper), Say("m", "Main "), Say("m", "answer"), End()];
        var (_, outcome) = await RunAsync(new() { Turn = turn }, CreateRequest(), sink);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Answer.ToString()).IsEqualTo("Main answer");
        await Assert.That(sink.Activities[1].Child!.Text.Trim()).IsEqualTo("Secret");
        await Assert.That(sink.Activities[2].Child!.State).IsEqualTo("Completed");
        await Assert.That(sink.Signs).IsEqualTo(1);
        await Assert.That(sink.SessionId).IsEqualTo(CodexScript.Main);
        await Assert.That(sink.HasStarted).IsTrue();
    }

    /// <summary>A v2 agent path makes direct messages unavailable on both sides of the link.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DirectInputIsUnavailableOnV2()
    {
        var sink = new RecordingSink(true);
        const string Child = "nested";
        var thread = Note("thread/started", """{"thread":{"id":"nested","parentThreadId":"origin","source":{"subAgent":{"thread_spawn":{"agent_path":"root/nested"}}}}}""");
        var (_, outcome) = await RunAsync(new() { Turn = [Start(), thread, Start(Child), End(Child), End()] }, CreateRequest(), sink);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        var active = sink.Activities[1].Child!;
        await Assert.That(active.CanMessage).IsFalse();
        await Assert.That(active.ControlId).IsNotEqualTo(Guid.Empty);
        await Assert.That(await sink.Controls!.SendAsync(active.ControlId, false, "No", CancellationToken.None)).Contains("unavailable");
    }

    /// <summary>Collaboration snapshots support providers without full child streams.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ChildSnapshotsAreReadOnly()
    {
        var sink = new RecordingSink(true);
        var report = Note("item/completed", """{"item":{"type":"collabAgentToolCall","agentsStates":{"sub":{"status":"errored","message":"No fixtures."}}}}""");
        var (_, outcome) = await RunAsync(new() { Turn = [Start(), report, report, End()] }, CreateRequest(), sink);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Activities[0].Child!.State).IsEqualTo("Failed");
        await Assert.That(sink.Activities[0].Child!.Text.Trim()).IsEqualTo("No fixtures.");
        await Assert.That(sink.Activities[1].Child!.Text).IsEmpty();
        await Assert.That(sink.Activities[0].Child!.ControlId).IsEqualTo(Guid.Empty);
    }

    /// <summary>Helpers can work longer than Codex itself. The run ends with the last one.</summary>
    /// <param name="status">How the turn of Codex ends.</param>
    /// <param name="reason">How the run ends.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Done, RunFailure.None)]
    [Arguments("interrupted", RunFailure.Agent)]
    internal async Task RunWaitsForHelpers(string status, RunFailure reason)
    {
        const string Second = "second";
        var sink = new RecordingSink(true);
        string[] turn = [Start(), Start(Helper), Start(Second), End(CodexScript.Main, status), End(Helper), Use("ls", Second), End(Second)];
        var (_, outcome) = await RunAsync(new() { Turn = turn }, CreateRequest(), sink);
        await Assert.That(outcome.Reason).IsEqualTo(reason);
        const int Events = 5;
        await Assert.That(sink.Activities.Count).IsEqualTo(Events);
        await Assert.That(sink.Activities[3].Child!.Tool).IsEqualTo("Command ls");
        await Assert.That(sink.Activities[3].Child!.Id).IsEqualTo(sink.Activities[1].Child!.Id);
    }

    /// <summary>Codex can go on after a helper has reported. Then only its last turn counts.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FurtherTurnCounts()
    {
        var sink = new RecordingSink(true);
        string[] turn = [Start(), Start(Helper), Say("a", "Wait."), End(), Start(), End(Helper), Say("b", "Done."), Fail(Breakdown, "\"other\"")];
        var (_, outcome) = await RunAsync(new() { Turn = turn }, CreateRequest(), sink);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Failure(Breakdown));
        await Assert.That(sink.Answer.ToString()).IsEqualTo("Wait.\n\nDone.");
    }

    /// <summary>A helper that says nothing any more does not hold the run up for ever. How the turn of Codex ended is kept.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SilentHelperIsGivenUp()
    {
        var (_, outcome) = await RunAsync(new() { Turn = [Start(), Start(Helper), End()] }, CreateRequest(), null, _short);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        (_, outcome) = await RunAsync(new() { Turn = [Start(), Start(Helper), Fail(Breakdown, "null")] }, CreateRequest(), null, _short);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Failure(Breakdown));
    }

    /// <summary>A helper that waits for a person is not given up, no matter how long the person takes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LateAnswerIsWaitedFor()
    {
        const int Longer = 5;
        var sink = new HeldSink();
        var script = new CodexScript { Turn = [Start(), Start(Helper), End(), Ask("1", CommandQuestion, Helper, Listing)], Rest = [End(Helper)] };
        var agent = new ScriptedAgent(script.Answer);
        var run = new CodexDriver(agent.Start, _short).RunAsync(_agent, CreateRequest(), sink, CancellationToken.None);
        await sink.Question.WaitAsync(Wait.Patience);
        await Task.Delay(_short * Longer);
        await Assert.That(run.IsCompleted).IsFalse();
        sink.Answer(true);
        await Assert.That(await run.WaitAsync(Wait.Patience)).IsEqualTo(RunOutcome.Success);
        await Assert.That(ReadDecisions(agent)).IsEquivalentTo(["1 accept"]);
    }

    /// <summary>A run that is stopped while a question is open ends at once.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StopWithdrawsTheQuestion()
    {
        var sink = new HeldSink();
        using var stop = new CancellationTokenSource();
        var agent = new ScriptedAgent(new CodexScript { Turn = [Start(), Ask("1", CommandQuestion, CodexScript.Main, Listing)] }.Answer);
        var run = new CodexDriver(agent.Start).RunAsync(_agent, CreateRequest(), sink, stop.Token);
        await sink.Question.WaitAsync(Wait.Patience);
        await stop.CancelAsync();
        await Assert.That(async () => await run.WaitAsync(Wait.Patience)).Throws<OperationCanceledException>();
        await Assert.That(ReadDecisions(agent)).IsEmpty();
    }

    /// <summary>
    /// The tokens of all conversations are added up. Each report of a conversation replaces the one before.
    /// Codex counts the earlier turns of a conversation as well, also those of one that a helper has copied, but this run has not used them.
    /// </summary>
    /// <param name="earlier">What is reported when the conversation opens: the conversation, all its tokens and those of its last request.</param>
    /// <param name="reports">What is reported during the turn.</param>
    /// <param name="expected">The tokens that were read and written.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("", "main 10 10, main 30 20, main 30 20, helper 5 5, helper 7 2, main 40 10", "47 470")]
    [Arguments("main 100 60", "main 110 10, helper 115 5, main 130 20", "35 350")]
    [Arguments("", "main 110 10, helper 115 5, main 130 20", "35 350")]
    internal async Task UsageIsAddedUp(string earlier, string reports, string expected)
    {
        var sink = new RecordingSink(true);
        var script = new CodexScript { Opening = Spend(earlier), Turn = [Start(), Start(Helper), .. Spend(reports), End(Helper), End()] };
        _ = await RunAsync(script, CreateRequest() with { SessionId = CodexScript.Main }, sink);
        await Assert.That($"{sink.Used.InputTokens} {sink.Used.OutputTokens}").IsEqualTo(expected);
    }

    /// <summary>Cache reads use the same resumed-thread baseline as other token counts.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PreservesCacheReads()
    {
        const long Cached = 15;
        const string Earlier = """{"threadId":"main","tokenUsage":{"total":{"inputTokens":100,"outputTokens":10,"cachedInputTokens":80}}}""";
        const string Current = """{"threadId":"main","tokenUsage":{"total":{"inputTokens":120,"outputTokens":12,"cachedInputTokens":95},"""
            + """ "last":{"inputTokens":20,"outputTokens":2,"cachedInputTokens":15}}}""";
        var script = new CodexScript { Opening = [Note(UsageUpdated, Earlier)], Turn = [Start(), Note(UsageUpdated, Current), End()] };
        var sink = new RecordingSink(true);
        _ = await RunAsync(script, CreateRequest() with { SessionId = CodexScript.Main }, sink);
        await Assert.That(sink.Used.CachedInputTokens).IsEqualTo(Cached);
    }

    /// <summary>A failed turn says what went wrong, and what it means for the account.</summary>
    /// <param name="message">What Codex says.</param>
    /// <param name="kind">The kind of error.</param>
    /// <param name="reason">Why the run failed.</param>
    /// <param name="state">The state of the account.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("The model is gone.", "\"modelNotFound\"", RunFailure.Agent, AccountState.Unknown)]
    [Arguments("The stream broke.", """{"responseStreamDisconnected":{"httpStatusCode":500}}""", RunFailure.Agent, AccountState.Unknown)]
    [Arguments("No more for now.", "\"usageLimitExceeded\"", RunFailure.UsageLimit, AccountState.UsedUpForNow)]
    [Arguments("No more for now.", "\"rateLimitExceeded\"", RunFailure.UsageLimit, AccountState.UsedUpForNow)]
    [Arguments("No more money.", "\"organizationSpendLimitExceeded\"", RunFailure.UsageLimit, AccountState.NoCredits)]
    internal async Task FailedTurnNamesTheReason(string message, string kind, RunFailure reason, AccountState state)
    {
        var (_, outcome) = await RunAsync(new() { Turn = [Start(), Fail(message, kind)] }, CreateRequest());
        await Assert.That(outcome).IsEqualTo(new(reason, message, 0) { Account = state });
    }

    /// <summary>A turn that somebody else has stopped is not a success.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task InterruptedTurnFails()
    {
        var (_, outcome) = await RunAsync(new() { Turn = [Start(), End(CodexScript.Main, "interrupted")] }, CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.Failure("The turn was interrupted."));
    }

    /// <summary>A call that Codex refuses ends the run with its words.</summary>
    /// <param name="broken">The call.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Begin)]
    [Arguments(Work)]
    internal async Task RefusedCallEndsTheRun(string broken)
    {
        var (_, outcome) = await RunAsync(new() { Broken = broken }, CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.Failure($"{broken} does not work"));
    }

    /// <summary>When the plan is used up, the run says when there is usage again.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsageLimitHasItsTime()
    {
        const string Message = "You've hit your usage limit.";
        var limits = Note("account/rateLimits/updated", """{"rateLimits":{"primary":{"usedPercent":100,"resetsAt":1900000000}}}""");
        var (_, outcome) = await RunAsync(new() { Turn = [Start(), limits, Fail(Message, "\"usageLimitExceeded\"")] }, CreateRequest());
        await Assert.That(outcome).IsEqualTo(RunOutcome.NoUsage(Message, AccountState.UsedUp, Reset));
    }

    /// <summary>Codex and its helpers get an answer to each question under the number they gave it. A question that nobody can answer gets an error.</summary>
    /// <param name="isAllowed">What the person says.</param>
    /// <param name="decision">What Codex hears.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true, "accept")]
    [Arguments(false, "decline")]
    internal async Task QuestionsAreAnswered(bool isAllowed, string decision)
    {
        var sink = new RecordingSink(isAllowed);
        var change = Note("item/started", $$$"""{"threadId":"{{{Helper}}}","item":{"type":"fileChange","id":"i","changes":[{"path":"a.txt"},{"path":"b.txt"}]}}""");
        var script = new CodexScript
        {
            Turn =
            [
                Start(), Start(Helper), change,
                Ask("7", CommandQuestion, CodexScript.Main, "\"command\":\"make\""),
                Ask("\"h-1\"", CommandQuestion, Helper, Listing),
                Ask("8", "item/fileChange/requestApproval", Helper, "\"reason\":\"It is outside.\""),
                Ask("9", "item/tool/requestUserInput", Helper, "\"questions\":[]"),
            ],
            Rest = [End(Helper), End()],
        };
        var (agent, outcome) = await RunAsync(script, CreateRequest(), sink);
        await Assert.That(outcome).IsEqualTo(RunOutcome.Success);
        await Assert.That(sink.Questions).IsEquivalentTo(new RunActivity[] { new(Command, "make"), new(Command, "ls"), new("Edit", "a.txt\nb.txt\nIt is outside.") });
        await Assert.That(ReadDecisions(agent)).IsEquivalentTo([$"7 {decision}", $"\"h-1\" {decision}", $"8 {decision}", "9 -32601"]);
    }

    /// <summary>A person always sees what a question is about, also when Codex gives no command.</summary>
    /// <param name="question">The question.</param>
    /// <param name="detail">What the person sees.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("\"command\":\"make\",\"reason\":\"It writes.\"", "make")]
    [Arguments("\"command\":null,\"reason\":\"It writes.\"", "It writes.")]
    [Arguments("\"networkApprovalContext\":{\"host\":\"nuget.org\",\"protocol\":\"https\"}", "Connect to nuget.org")]
    [Arguments("\"command\":\"make\",\"networkApprovalContext\":{\"host\":\"nuget.org\",\"protocol\":\"https\"}", "make\nConnect to nuget.org")]
    internal async Task QuestionIsExplained(string question, string detail)
    {
        var sink = new RecordingSink(true);
        _ = await RunAsync(new() { Turn = [Start(), Ask("1", CommandQuestion, CodexScript.Main, question)], Rest = [End()] }, CreateRequest(), sink);
        await Assert.That(sink.Questions).HasSingleItem();
        await Assert.That(sink.Questions[0]).IsEqualTo(new(Command, detail));
    }

    /// <summary>Messages do not run into each other, and a tool between them separates them already.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MessagesAreSeparated()
    {
        var sink = new RecordingSink(true);
        var thought = Note("item/reasoning/summaryTextDelta", """{"threadId":"main","delta":"Hm"}""");
        string[] turn = [Start(), Say("a", "One"), Say("a", " more."), Say("b", "Two."), Use("ls"), Say("c", "Three."), thought, End()];
        _ = await RunAsync(new() { Turn = turn }, CreateRequest(), sink);
        await Assert.That(sink.Answer.ToString()).IsEqualTo("One more.\n\nTwo.Three.");
        await Assert.That(sink.Reasoning.ToString()).IsEqualTo("Hm");
    }

    /// <summary>Describes models in the order in which they are listed.</summary>
    /// <param name="models">The models.</param>
    /// <returns>The description.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Describe(ModelInfo[] models) =>
        string.Join("; ", Array.ConvertAll(models, static model => $"{model.Id} {model.IsDefault} {model.DefaultEffort} {string.Join('+', model.Efforts)}"));

    /// <summary>Reads a text among the parameters of a call.</summary>
    /// <param name="call">The call.</param>
    /// <param name="name">The name.</param>
    /// <returns>The text, or an empty string when there is none.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string ReadText(JsonElement call, string name) => call.GetProperty(Parameters).TryGetProperty(name, out var value) ? value.GetString()! : string.Empty;

    /// <summary>Reads what the agent heard about its questions.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>The number of each question and the answer.</returns>
    private static string[] ReadDecisions(ScriptedAgent agent)
    {
        var answers = Array.FindAll(agent.Received.ToArray(), static message => !message.TryGetProperty("method", out _));
        return Array.ConvertAll(answers, static answer =>
        {
            var decision = answer.TryGetProperty("result", out var result) ? result.GetProperty("decision") : answer.GetProperty("error").GetProperty("code");
            return $"{answer.GetProperty("id").GetRawText()} {decision}";
        });
    }

    /// <summary>Carries out a run.</summary>
    /// <param name="script">What Codex says.</param>
    /// <param name="request">The run.</param>
    /// <param name="sink">Receives the output, or null when nobody looks at it.</param>
    /// <param name="patience">How long helpers may be silent, or null for the usual time.</param>
    /// <returns>The agent and how the run ended.</returns>
    private static async Task<(ScriptedAgent Agent, RunOutcome Outcome)> RunAsync(CodexScript script, RunRequest request, RecordingSink? sink = null, TimeSpan? patience = null)
    {
        var agent = new ScriptedAgent(script.Answer);
        var run = new CodexDriver(agent.Start, patience).RunAsync(_agent, request, sink ?? new(true), CancellationToken.None);
        return (agent, await run.WaitAsync(Wait.Patience));
    }

    /// <summary>Creates a run that leaves the choice to Codex.</summary>
    /// <returns>The run.</returns>
    private static RunRequest CreateRequest() =>
        new(Guid.NewGuid(), "id", "Codex", string.Empty, string.Empty, PermissionLevel.Supervised, "work", string.Empty, "go", string.Empty, Guid.Empty, 0);

    /// <summary>Creates a report.</summary>
    /// <param name="method">The kind of report.</param>
    /// <param name="content">The content.</param>
    /// <returns>The line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Note(string method, string content) => $$"""{"method":"{{method}}","params":{{content}}}""";

    /// <summary>Reports that a turn begins.</summary>
    /// <param name="thread">The conversation.</param>
    /// <returns>The line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Start(string thread = CodexScript.Main) => Note("turn/started", $$$"""{"threadId":"{{{thread}}}","turn":{"id":"t","status":"inProgress","error":null}}""");

    /// <summary>Reports that a turn ends.</summary>
    /// <param name="thread">The conversation.</param>
    /// <param name="status">How it ends.</param>
    /// <param name="error">What went wrong.</param>
    /// <returns>The line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string End(string thread = CodexScript.Main, string status = Done, string error = "null") =>
        Note("turn/completed", $$$"""{"threadId":"{{{thread}}}","turn":{"id":"t","status":"{{{status}}}","error":{{{error}}}}}""");

    /// <summary>Reports that the turn of the run fails.</summary>
    /// <param name="message">What Codex says.</param>
    /// <param name="kind">The kind of error.</param>
    /// <returns>The line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Fail(string message, string kind) => End(CodexScript.Main, "failed", $$"""{"message":"{{message}}","codexErrorInfo":{{kind}}}""");

    /// <summary>Reports a piece of a message.</summary>
    /// <param name="item">The message.</param>
    /// <param name="text">The piece.</param>
    /// <param name="thread">The conversation.</param>
    /// <returns>The line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Say(string item, string text, string thread = CodexScript.Main) =>
        Note("item/agentMessage/delta", $$"""{"threadId":"{{thread}}","turnId":"t","itemId":"{{item}}","delta":"{{text}}"}""");

    /// <summary>Reports a command.</summary>
    /// <param name="command">The command.</param>
    /// <param name="thread">The conversation.</param>
    /// <returns>The line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Use(string command, string thread = CodexScript.Main) =>
        Note("item/started", $$$"""{"threadId":"{{{thread}}}","item":{"type":"commandExecution","id":"c","command":"{{{command}}}"}}""");

    /// <summary>Asks for something.</summary>
    /// <param name="id">The number of the question as JSON.</param>
    /// <param name="method">The kind of question.</param>
    /// <param name="thread">The conversation.</param>
    /// <param name="content">What the question is about.</param>
    /// <returns>The line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Ask(string id, string method, string thread, string content) =>
        $$$"""{"id":{{{id}}},"method":"{{{method}}}","params":{"threadId":"{{{thread}}}","itemId":"i",{{{content}}}}}""";

    /// <summary>Reports the used tokens. Ten times as many are written as read.</summary>
    /// <param name="reports">The conversation, all its tokens and those of its last request, for each report.</param>
    /// <returns>The lines.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string[] Spend(string reports) => Array.ConvertAll(reports.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), static report =>
    {
        var parts = report.Split(' ');
        var (total, last) = (Count(parts[1]), Count(parts[^1]));
        return Note(UsageUpdated, $$$"""{"threadId":"{{{parts[0]}}}","turnId":"t","tokenUsage":{"total":{{{total}}},"last":{{{last}}}}}""");
    });

    /// <summary>Describes a number of tokens.</summary>
    /// <param name="tokens">The tokens that were read.</param>
    /// <returns>The description.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Count(string tokens) => $$"""{"inputTokens":{{tokens}},"outputTokens":{{tokens}}0}""";
}
