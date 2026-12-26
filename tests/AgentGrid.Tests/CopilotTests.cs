// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using ReactiveUI.Primitives;

namespace AgentGrid.Tests;

/// <summary>Tests how AgentGrid asks GitHub Copilot about itself, and how it notices that the account has no usage left.</summary>
internal sealed class CopilotTests
{
    /// <summary>What Copilot says when its credits are used up.</summary>
    private const string Exceeded = "You have exceeded your premium request allowance.";

    /// <summary>Copilot's name for that.</summary>
    private const string ExceededCode = "quota_exceeded";

    /// <summary>The event with which Copilot goes on.</summary>
    private const string NextTurn = "assistant.turn_start";

    /// <summary>The empty content of an event.</summary>
    private const string Nothing = "{}";

    /// <summary>The model in the settings.</summary>
    private const string OwnModel = "sol";

    /// <summary>The arguments of the server mode.</summary>
    private const string Serving = "--headless --no-auto-update --log-level none --stdio";

    /// <summary>The arguments of the protocol for editors.</summary>
    private const string Editing = "--acp";

    /// <summary>The name of the settings file.</summary>
    private const string SettingsFile = "settings.json";

    /// <summary>The product under test.</summary>
    private static readonly AgentProduct _product = AgentProducts.Find(AgentKind.Copilot);

    /// <summary>How long the fakes are given that do not answer.</summary>
    private static readonly TimeSpan _short = TimeSpan.FromMilliseconds(200);

    /// <summary>The server mode names the version, the models with their efforts, the skills and the servers, without a conversation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ServerDescribesCopilot()
    {
        using var home = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(home.Path, SettingsFile), $$"""{"model":"{{OwnModel}}"}""");
        await File.WriteAllTextAsync(Path.Combine(home.Path, "mcp-config.json"), """{"mcpServers":{"tickets":{},"old":{"enabled":false}}}""");
        var copilot = new FakeCopilot();
        var found = await CreateDriver(copilot).ProbeAsync(FakeCopilot.Describe(home.Path), CancellationToken.None);

        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(found.Version).IsEqualTo("1.2.3");
        var models = Array.ConvertAll(found.Models, static model => $"{model.Id}|{model.Name}|{model.Description}|{model.IsDefault}|{string.Join('+', model.Efforts)}|{model.DefaultEffort}");
        await Assert.That(models).IsEquivalentTo(["auto|Auto||False||", "sol|Sol|Powerful, very high cost|True|low+medium+high+max|medium", "haiku|haiku|Lightweight|False||"]);
        await Assert.That(Array.ConvertAll(found.Skills, static skill => skill.Name)).IsEquivalentTo(["release-notes"]);
        await Assert.That(found.Servers).IsEquivalentTo(["tickets"]);
        await Assert.That(found.Account).IsEqualTo(AccountState.Ready);
        await Assert.That(copilot.Agent.Starts).IsEquivalentTo([Serving]);
        await Assert.That(copilot.Agent.Agent!.Environment["COPILOT_AUTO_UPDATE"]).IsEqualTo("false");
        await Assert.That(copilot.Agent.Find("session/new")).IsEmpty();
    }

    /// <summary>The settings can have comments, as Copilot writes them itself, and the mark with which some editors begin a file.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="model">The model that is found.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("// My settings\n{\n  /* fast */ \"model\": \"sol\",\n}\n", OwnModel)]
    [Arguments("\uFEFF{\"model\":\"sol\"}", OwnModel)]
    [Arguments("{\"theme\":\"dark\", // only this\n \"list\": [1, 2, /* more */ ], }", "")]
    [Arguments("// Nothing yet\n", "")]
    [Arguments("{\"model\":", "")]
    [Arguments("", "")]
    internal async Task OwnModelIsRead(string settings, string model)
    {
        using var home = new TestFolder();
        await File.WriteAllTextAsync(Path.Combine(home.Path, SettingsFile), settings);
        await Assert.That(await ToolLists.ReadModelAsync(FakeCopilot.Describe(home.Path), _product, CancellationToken.None)).IsEqualTo(model);
    }

    /// <summary>The owner's arguments stay, and a program that is started in an unknown way is not asked.</summary>
    /// <param name="arguments">The owner's arguments.</param>
    /// <param name="starts">The arguments of the starts.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("--acp --experimental", $"--experimental {Serving}")]
    [Arguments("serve", "serve")]
    internal async Task OwnArgumentsStay(string arguments, string starts)
    {
        using var home = new TestFolder();
        var copilot = new FakeCopilot();
        var agent = FakeCopilot.Describe(home.Path) with { Arguments = arguments.Split(' ') };
        var found = await CreateDriver(copilot).ProbeAsync(agent, CancellationToken.None);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(copilot.Agent.Starts).IsEquivalentTo([starts]);
    }

    /// <summary>The usage of the account says whether it can work. What is missing or does not fit together says nothing.</summary>
    /// <param name="quotas">What Copilot says about the usage.</param>
    /// <param name="plan">The plan.</param>
    /// <param name="state">What it means.</param>
    /// <param name="resetsAt">When the account has usage again.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(FakeCopilot.Enough, "individual", AccountState.Ready, 0)]
    [Arguments(FakeCopilot.UsedUp, "individual", AccountState.UsedUp, FakeCopilot.Reset)]
    [Arguments(FakeCopilot.Empty, "business", AccountState.NoCredits, 0)]
    [Arguments("""{"premium_interactions":{"remainingPercentage":0,"hasQuota":false,"resetDate":"soon"}}""", "individual", AccountState.NoCredits, 0)]
    [Arguments("""{"premium_interactions":{"remainingPercentage":0,"resetDate":"2027-01-01"}}""", "individual", AccountState.UsedUp, FakeCopilot.Reset)]
    [Arguments("""{"premium_interactions":{"remainingPercentage":48.175}}""", "individual", AccountState.Ready, 0)]
    [Arguments("""{"premium_interactions":{"remainingPercentage":0.4}}""", "individual", AccountState.Ready, 0)]
    [Arguments("""{"premium_interactions":{"remainingPercentage":0,"hasQuota":false,"overageAllowedWithExhaustedQuota":true}}""", "individual", AccountState.Ready, 0)]
    [Arguments("""{"premium_interactions":{"remainingPercentage":0,"hasQuota":false,"usageAllowedWithExhaustedQuota":true}}""", "business", AccountState.Ready, 0)]
    [Arguments("""{"premium_interactions":{"remainingPercentage":100,"hasQuota":false,"isUnlimitedEntitlement":true}}""", "business", AccountState.Ready, 0)]
    [Arguments("""{"chat":{"remainingPercentage":80},"premium_interactions":{"remainingPercentage":0,"hasQuota":false}}""", "free", AccountState.Ready, 0)]
    [Arguments("""{"chat":{"remainingPercentage":0,"resetDate":"2027-01-01"},"premium_interactions":{"remainingPercentage":50}}""", "free", AccountState.UsedUp, FakeCopilot.Reset)]
    [Arguments("""{"chat":{"remainingPercentage":0},"premium_interactions":{"remainingPercentage":50}}""", "individual", AccountState.Ready, 0)]
    [Arguments(FakeCopilot.UsedUp, "free", AccountState.Unknown, 0)]
    [Arguments(FakeCopilot.UsedUp, "", AccountState.UsedUp, FakeCopilot.Reset)]
    [Arguments("""{"chat":{"remainingPercentage":80},"premium_interactions":{"remainingPercentage":0}}""", "", AccountState.Unknown, 0)]
    [Arguments("""{"premium_interactions":{"entitlementRequests":300}}""", "individual", AccountState.Unknown, 0)]
    [Arguments("""{"premium_interactions":null}""", "individual", AccountState.Unknown, 0)]
    [Arguments(Nothing, "individual", AccountState.Unknown, 0)]
    internal async Task AccountIsJudged(string quotas, string plan, AccountState state, long resetsAt)
    {
        using var home = new TestFolder();
        var copilot = new FakeCopilot { Quotas = quotas, Plan = plan };
        var report = await CreateDriver(copilot).CheckAccountAsync(FakeCopilot.Describe(home.Path), CancellationToken.None);
        await Assert.That(report with { Usage = null }).IsEqualTo(new(state, resetsAt));
        await Assert.That(copilot.Agent.Starts).IsEquivalentTo([Serving]);
        await Assert.That(copilot.Agent.Find("models.list")).IsEmpty();
    }

    /// <summary>The credits at GitHub say nothing about an agent whose owner pays another provider.</summary>
    /// <param name="variable">The variable that names the provider.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("COPILOT_PROVIDER_BASE_URL")]
    [Arguments("COPILOT_OFFLINE")]
    [Arguments("COPILOT_PROVIDERS_CONFIG")]
    internal async Task OwnProviderNeedsNoCredits(string variable)
    {
        using var home = new TestFolder();
        var agent = FakeCopilot.Describe(home.Path);
        agent = agent with { Environment = new Dictionary<string, string>(agent.Environment) { [variable] = "yes" } };
        var driver = CreateDriver(new() { Quotas = FakeCopilot.UsedUp });
        await Assert.That((await driver.CheckAccountAsync(agent, CancellationToken.None)).State).IsEqualTo(AccountState.Unknown);
        var found = await driver.ProbeAsync(agent, CancellationToken.None);
        await Assert.That(found.Models).IsNotEmpty();
        await Assert.That(found.Account).IsEqualTo(AccountState.Unknown);
        await Assert.That(found.LimitedUntil).IsEqualTo(default);
    }

    /// <summary>A Copilot whose server mode is missing, broken or silent is described with the protocol for editors.</summary>
    /// <param name="failure">What is wrong with it.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("missing")]
    [Arguments("closed")]
    [Arguments("silent")]
    [Arguments("text")]
    internal async Task BrokenServerIsReplaced(string failure)
    {
        using var home = new TestFolder();
        var copilot = new FakeCopilot();
        var agent = FakeCopilot.Describe(home.Path);
        var driver = new AcpDriver(_product, Start) { ServerPatience = _short };

        await Assert.That(await driver.CheckAccountAsync(agent, CancellationToken.None)).IsEqualTo(default);
        var found = await driver.ProbeAsync(agent, CancellationToken.None);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(Array.ConvertAll(found.Models, static model => model.Id)).IsEquivalentTo(["auto", OwnModel]);
        await Assert.That(found.Skills).IsEmpty();
        await Assert.That(found.Account).IsEqualTo(AccountState.Unknown);
        await Assert.That(copilot.Agent.Starts).IsEquivalentTo([Editing]);

        AgentProcess Start(AgentSpec spec, string folder, IEnumerable<string> arguments)
        {
            string[] words = [.. arguments];
            return Array.IndexOf(words, FakeCopilot.ServerArgument) < 0 ? copilot.Agent.Start(spec, folder, words) : StartBroken(failure, spec, folder);
        }
    }

    /// <summary>The user can stop the question, which is not the same as a Copilot that does not answer.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task QuestionCanBeStopped()
    {
        using var home = new TestFolder();
        using var stop = new CancellationTokenSource(_short);
        var driver = new AcpDriver(_product, new ScriptedAgent(static _ => []).Start);
        await Assert.That(async () => await driver.CheckAccountAsync(FakeCopilot.Describe(home.Path), stop.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>What the server mode has said about the account counts, even when it cannot list the models.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AccountIsKnownWithoutModels()
    {
        using var home = new TestFolder();
        var copilot = new FakeCopilot { Quotas = FakeCopilot.UsedUp, BrokenCall = "models.list" };
        var found = await CreateDriver(copilot).ProbeAsync(FakeCopilot.Describe(home.Path), CancellationToken.None);
        await Assert.That(found.Problem).IsEmpty();
        await Assert.That(found.Models).IsNotEmpty();
        await Assert.That(copilot.Agent.Starts).IsEquivalentTo([Serving, Editing]);
        await Assert.That(found.Account).IsEqualTo(AccountState.UsedUp);
        await Assert.That(found.LimitedUntil.ToUnixTimeSeconds()).IsEqualTo(FakeCopilot.Reset);
    }

    /// <summary>A used up account is published as such before it has done any work.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsedUpAccountIsPublished()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var environment = new Dictionary<string, string>(FakeCopilot.Describe(Path.Combine(folder.Path, "home")).Environment);
        store.SaveSettings(new() { DefaultFolder = folder.Path, Agents = [new() { Kind = AgentKind.Copilot, Path = "one", Environment = environment }] });

        // A real Copilot on this computer has another name, so it is not found.
        var driver = new AcpDriver(_product with { Command = "agentgrid-has-no-such-agent" }, new FakeCopilot { Quotas = FakeCopilot.UsedUp }.Agent.Start);
        var time = new ManualTime();
        using var catalog = new AgentCatalog(store, new(store), [driver], time);
        await catalog.RefreshAsync(CancellationToken.None);
        AgentInstallation[] found = [];
        using var subscription = catalog.Installations.Subscribe(value => found = value);
        var copilot = await Assert.That(found).HasSingleItem();
        await Assert.That(copilot!.IsUsable).IsTrue();
        await Assert.That(copilot.Account).IsEqualTo(AccountState.UsedUp);
        await Assert.That(copilot.LimitedUntil.ToUnixTimeSeconds()).IsEqualTo(FakeCopilot.Reset);
        await Assert.That(copilot.IsAvailable(time.GetUtcNow())).IsFalse();
    }

    /// <summary>A turn that Copilot calls a success has failed when the usage has ended it. The account says until when.</summary>
    /// <param name="code">Copilot's name for the problem.</param>
    /// <param name="message">What it says.</param>
    /// <param name="quotas">What it says about the usage afterwards.</param>
    /// <param name="state">What that means.</param>
    /// <param name="resetsAt">When the account has usage again.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(ExceededCode, Exceeded, FakeCopilot.UsedUp, AccountState.UsedUp, FakeCopilot.Reset)]
    [Arguments(ExceededCode, Exceeded, FakeCopilot.Empty, AccountState.NoCredits, 0)]
    [Arguments(ExceededCode, Exceeded, FakeCopilot.Enough, AccountState.UsedUpForNow, 0)]
    [Arguments(ExceededCode, Exceeded, Nothing, AccountState.UsedUpForNow, 0)]
    [Arguments("free_quota_exceeded", "Upgrade to go on.", FakeCopilot.UsedUp, AccountState.UsedUp, FakeCopilot.Reset)]
    [Arguments("user_weekly_rate_limited", "You have hit your weekly rate limit.", FakeCopilot.Enough, AccountState.UsedUpForNow, 0)]
    [Arguments("", "You are out of your included AI credits.", FakeCopilot.Empty, AccountState.NoCredits, 0)]
    [Arguments(ExceededCode, "", FakeCopilot.UsedUp, AccountState.UsedUp, FakeCopilot.Reset)]
    internal async Task UsageEndsTheRun(string code, string message, string quotas, AccountState state, long resetsAt)
    {
        var copilot = new FakeCopilot { Quotas = quotas, Turn = [FakeCopilot.Error(code, message), FakeCopilot.TurnEnd] };
        var outcome = await RunAsync(copilot, new(true));
        await Assert.That(outcome.Reason).IsEqualTo(RunFailure.UsageLimit);
        await Assert.That(outcome.Message).IsNotEmpty().And.Contains(message);
        await Assert.That(outcome.Account).IsEqualTo(state);
        await Assert.That(outcome.ResetsAt).IsEqualTo(resetsAt);
        await Assert.That(copilot.Agent.Starts).IsEquivalentTo([Editing, Serving]);
    }

    /// <summary>The reason of the end counts, no matter how Copilot ends the turn.</summary>
    /// <param name="end">The end.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"jsonrpc":"2.0","id":@turn,"error":{"code":-32603,"message":"Internal error"}}""")]
    [Arguments("""{"jsonrpc":"2.0","id":@turn,"result":{"stopReason":"refusal"}}""")]
    internal async Task UsageExplainsAFailedTurn(string end)
    {
        var outcome = await RunAsync(new() { Quotas = FakeCopilot.UsedUp, Turn = [FakeCopilot.Error(ExceededCode, Exceeded), end] }, new(true));
        await Assert.That(outcome.Reason).IsEqualTo(RunFailure.UsageLimit);
        await Assert.That(outcome.ResetsAt).IsEqualTo(FakeCopilot.Reset);
    }

    /// <summary>Another problem fails the run, but it says nothing about the account.</summary>
    /// <param name="code">Copilot's name for the problem.</param>
    /// <param name="message">What it says.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("session_quota_exceeded", "The quota of this conversation is used up.")]
    [Arguments("billing_not_configured", "The quota needs a payment.")]
    [Arguments("", "You have reached the credit limit for this session.")]
    [Arguments("model_not_supported", "The model is not available.")]
    internal async Task OtherErrorFailsTheRun(string code, string message)
    {
        var copilot = new FakeCopilot { Quotas = FakeCopilot.UsedUp, Turn = [FakeCopilot.Error(code, message), FakeCopilot.TurnEnd] };
        await Assert.That(await RunAsync(copilot, new(true))).IsEqualTo(RunOutcome.Failure(message));
        await Assert.That(copilot.Agent.Starts).HasSingleItem();
    }

    /// <summary>An older Copilot only writes the error as text. It counts when the account agrees, because an answer can also quote an error.</summary>
    /// <param name="text">The end of the answer.</param>
    /// <param name="quotas">What Copilot says about the usage.</param>
    /// <param name="reason">How the run ends.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments($"Error: {Exceeded}", FakeCopilot.UsedUp, RunFailure.UsageLimit)]
    [Arguments($"Error: {Exceeded}", FakeCopilot.Enough, RunFailure.None)]
    [Arguments($"Error: {Exceeded}", Nothing, RunFailure.None)]
    [Arguments("Error: the file does not exist.", FakeCopilot.UsedUp, RunFailure.None)]
    [Arguments($"The page says: {Exceeded}", FakeCopilot.UsedUp, RunFailure.None)]
    internal async Task WrittenErrorIsChecked(string text, string quotas, RunFailure reason)
    {
        var sink = new RecordingSink(true);
        var outcome = await RunAsync(new() { Quotas = quotas, Turn = [FakeCopilot.Say("Done. "), FakeCopilot.Say(text), FakeCopilot.TurnEnd] }, sink);
        await Assert.That(outcome.Reason).IsEqualTo(reason);
        await Assert.That(outcome.ResetsAt).IsEqualTo(reason == RunFailure.None ? 0 : FakeCopilot.Reset);
        await Assert.That(sink.Answer.ToString()).IsEqualTo($"Done. {text}");
    }

    /// <summary>Copilot can go on after an error, for example with another model.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ErrorBeforeANewTurnIsForgotten()
    {
        string[] turn = [FakeCopilot.Say($"Error: {Exceeded}"), FakeCopilot.Error(ExceededCode, Exceeded), FakeCopilot.Event(NextTurn, Nothing), FakeCopilot.TurnEnd];
        await Assert.That(await RunAsync(new() { Quotas = FakeCopilot.UsedUp, Turn = turn }, new(true))).IsEqualTo(RunOutcome.Success);
    }

    /// <summary>The error of a helper is not one of the run, and its next turn does not hide an error of the run.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HelpersDoNotCount()
    {
        const string Helper = ""","agentId":"helper-1" """;
        var problem = FakeCopilot.Error(ExceededCode, Exceeded, Helper);
        await Assert.That(await RunAsync(new() { Quotas = FakeCopilot.UsedUp, Turn = [problem, FakeCopilot.TurnEnd] }, new(true))).IsEqualTo(RunOutcome.Success);
        string[] turn = [FakeCopilot.Error(ExceededCode, Exceeded), FakeCopilot.Event(NextTurn, Nothing, Helper), FakeCopilot.TurnEnd];
        await Assert.That((await RunAsync(new() { Turn = turn }, new(true))).Reason).IsEqualTo(RunFailure.UsageLimit);
    }

    /// <summary>An old error that Copilot repeats with an old conversation does not fail the next turn.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RepeatedErrorDoesNotCount()
    {
        var copilot = new FakeCopilot { Past = [FakeCopilot.Error(ExceededCode, Exceeded)] };
        await Assert.That(await RunAsync(copilot, new(true), sessionId: "s-0")).IsEqualTo(RunOutcome.Success);
        await Assert.That(copilot.Agent.Find("session/load")).HasSingleItem();
    }

    /// <summary>Copilot is asked for the errors that it does not report by itself.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ErrorsAreAskedFor()
    {
        var copilot = new FakeCopilot();
        _ = await RunAsync(copilot, new(true));
        var wishes = copilot.Agent.Find("initialize")[0].GetProperty("params").GetProperty("clientCapabilities").GetProperty("_meta").GetProperty("github.com/copilot").GetProperty("events");
        await Assert.That(wishes.GetRawText()).IsEqualTo($"""["session.error","{NextTurn}"]""");
    }

    /// <summary>A model that does not have the wanted effort works with its own, and the run says so.</summary>
    /// <param name="effort">The wanted effort.</param>
    /// <param name="calls">How often it is set.</param>
    /// <param name="notes">How often the run says that it is missing.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("low", 1, 0)]
    [Arguments("max", 0, 1)]
    [Arguments("", 0, 0)]
    internal async Task MissingEffortIsReported(string effort, int calls, int notes)
    {
        var copilot = new FakeCopilot();
        var sink = new RecordingSink(true);
        await Assert.That(await RunAsync(copilot, sink, effort)).IsEqualTo(RunOutcome.Success);
        await Assert.That(copilot.Agent.Find("session/set_config_option").Length).IsEqualTo(calls);
        await Assert.That(sink.Activities.Count).IsEqualTo(notes);
        await Assert.That(sink.Activities.TrueForAll(activity => activity.Title == "Effort" && activity.Detail.Contains(effort))).IsTrue();
    }

    /// <summary>Creates a driver for a pretend Copilot.</summary>
    /// <param name="copilot">The Copilot.</param>
    /// <returns>The driver.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static AcpDriver CreateDriver(FakeCopilot copilot) => new(_product, copilot.Agent.Start);

    /// <summary>Starts a server mode that does not work.</summary>
    /// <param name="failure">What is wrong with it.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="folder">The folder to work in.</param>
    /// <returns>The connection to it.</returns>
    /// <exception cref="InvalidOperationException">It cannot be started.</exception>
    private static AgentProcess StartBroken(string failure, AgentSpec agent, string folder) => failure switch
    {
        "missing" => throw new InvalidOperationException("Copilot could not be started."),
        "closed" => new(Stream.Null, Stream.Null),
        "text" => new(Stream.Null, new MemoryStream("Content-Length: 5\r\n\r\nhello"u8.ToArray())),
        _ => new ScriptedAgent(static _ => []).Start(agent, folder, []),
    };

    /// <summary>Sends a prompt.</summary>
    /// <param name="copilot">The Copilot.</param>
    /// <param name="sink">Receives the output.</param>
    /// <param name="effort">The wanted effort.</param>
    /// <param name="sessionId">The conversation to continue.</param>
    /// <returns>How the run ended.</returns>
    private static async Task<RunOutcome> RunAsync(FakeCopilot copilot, RecordingSink sink, string effort = "", string sessionId = "")
    {
        using var folder = new TestFolder();
        var request = new RunRequest(Guid.NewGuid(), "id", "Copilot", string.Empty, effort, PermissionLevel.Full, folder.Path, string.Empty, "go", sessionId, Guid.Empty, 0);
        return await CreateDriver(copilot).RunAsync(FakeCopilot.Describe(folder.Path), request, sink, CancellationToken.None);
    }
}
