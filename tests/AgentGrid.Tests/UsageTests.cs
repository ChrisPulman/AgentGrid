// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how the used part of the limits of an account is read and shown.</summary>
internal sealed class UsageTests
{
    /// <summary>What a real Claude Code says, without the parts that nobody reads.</summary>
    private const string Claude = """
        {"five_hour":null,"seven_day":{"utilization":65,"resets_at":"2030-03-17T17:46:40+00:00"},"limits":[
        {"kind":"session","group":"session","percent":12.6,"resets_at":null,"scope":null},
        {"kind":"weekly_all","group":"weekly","percent":65,"resets_at":"2030-03-17T17:46:40+00:00","scope":null},
        {"kind":"weekly_scoped","group":"weekly","percent":90,"resets_at":"2030-03-17T17:46:40+00:00","scope":{"model":{"id":null,"display_name":"Fable"}}}]}
        """;

    /// <summary>The time of the reset.</summary>
    private const long Reset = 1_900_000_000;

    /// <summary>A name of an agent.</summary>
    private const string Name = "Agent";

    /// <summary>The name of a limit.</summary>
    private const string Weekly = "Weekly";

    /// <summary>A percentage.</summary>
    private const int Some = 65;

    /// <summary>The degrees of that percentage.</summary>
    private const double SomeDegrees = 234;

    /// <summary>Half an hour before the reset.</summary>
    private static readonly DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(Reset).AddMinutes(-30);

    /// <summary>Every limit of Claude gets its name, and only the one for a single model is not for all work.</summary>
    /// <param name="report">What Claude says.</param>
    /// <param name="expected">The limits.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Claude, "5 hours 13 0 True, Weekly · all models 65 1900000000 True, Weekly · Fable 90 1900000000 False")]
    [Arguments("""{"five_hour":{"utilization":8},"seven_day":{"utilization":120,"resets_at":"soon"}}""", "5 hours 8 0 True, Weekly · all models 100 0 True")]
    [Arguments("""{"limits":[{"group":"other","percent":5,"scope":{"model":null}},{"group":"weekly"}]}""", "Limit · some work 5 0 False")]
    [Arguments("{}", "")]
    [Arguments("null", "unknown")]
    internal async Task ClaudeIsRead(string report, string expected) =>
        await Assert.That(Describe(UsageReader.ReadClaude(Parse(report)))).IsEqualTo(expected);

    /// <summary>The limits of Codex are named after their length.</summary>
    /// <param name="report">What Codex says.</param>
    /// <param name="expected">The limits.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"primary":{"usedPercent":7,"windowDurationMins":10080,"resetsAt":1900000000},"secondary":null}""", "Weekly 7 1900000000 True")]
    [Arguments("""{"primary":{"usedPercent":7,"windowDurationMins":300},"secondary":{"usedPercent":8,"windowDurationMins":1440}}""", "5 hours 7 0 True, Daily 8 0 True")]
    [Arguments("""{"primary":{"usedPercent":7,"windowDurationMins":43200},"secondary":{"usedPercent":8,"windowDurationMins":30}}""", "30 days 7 0 True, 30 minutes 8 0 True")]
    [Arguments("""{"primary":{"usedPercent":7}}""", "Plan 7 0 True")]
    [Arguments("{}", "")]
    [Arguments("null", "unknown")]
    internal async Task CodexIsRead(string report, string expected) =>
        await Assert.That(Describe(UsageReader.ReadCodex(Parse(report)))).IsEqualTo(expected);

    /// <summary>Copilot says what is left, and a plan without a limit has nothing to show.</summary>
    /// <param name="quotas">What Copilot says.</param>
    /// <param name="plan">The plan.</param>
    /// <param name="expected">The limits.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"premium_interactions":{"remainingPercentage":48.175,"resetDate":"2030-03-17T17:46:40Z"}}""", "individual", "Monthly · credits 52 1900000000 True")]
    [Arguments("""{"chat":{"remainingPercentage":80}}""", "free", "Monthly · chat 20 0 True")]
    [Arguments("""{"premium_interactions":{"remainingPercentage":100,"isUnlimitedEntitlement":true}}""", "business", "unknown")]
    internal async Task CopilotIsRead(string quotas, string plan, string expected)
    {
        using var home = new TestFolder();
        var driver = new AcpDriver(AgentProducts.Find(AgentKind.Copilot), new FakeCopilot { Quotas = quotas, Plan = plan }.Agent.Start);
        await Assert.That(Describe((await driver.CheckAccountAsync(FakeCopilot.Describe(home.Path), CancellationToken.None)).Usage)).IsEqualTo(expected);
    }

    /// <summary>Claude is asked without a prompt, both with its models and later only for the usage. An older version does not know the question.</summary>
    /// <param name="isKnown">Whether it does.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task ClaudeIsAsked(bool isKnown)
    {
        using var folder = new TestFolder();
        ModelInfo[] models = [new("m", "M", string.Empty, IsDefault: false, []) { FullId = "m" }];
        var reply = $$$$"""{"type":"control_response","response":{"subtype":"success","request_id":"ID","response":{"rate_limits":{{{{Claude.ReplaceLineEndings(string.Empty)}}}}}}}""";
        var answers = isKnown ? new ClaudeAnswers("m", models) { Usage = reply } : new("m", models);
        var agent = new AgentSpec("id", AgentKind.Claude, Name, "claude", new Dictionary<string, string> { ["CLAUDE_CONFIG_DIR"] = folder.Path });
        var script = new ScriptedAgent(answers.Answer);
        var driver = new ClaudeDriver(script.Start);
        var found = await driver.ProbeAsync(agent, CancellationToken.None);
        await Assert.That(found.Usage.Length).IsEqualTo(isKnown ? Claude.Split("\"kind\"").Length - 1 : 0);
        await Assert.That(found.IsPartial).IsFalse();
        var report = await driver.CheckAccountAsync(agent, CancellationToken.None);
        await Assert.That(report.State).IsEqualTo(AccountState.Unknown);
        await Assert.That(report.Usage is not null).IsEqualTo(isKnown);
        await Assert.That(Array.Exists(script.Received.ToArray(), static message => message.GetProperty("type").GetString() == "user")).IsFalse();
    }

    /// <summary>The masters hear of a new number once, and a check without an answer keeps the last one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewsArePublishedOnce()
    {
        using var catalog = new TestCatalog(new(), [Name]);
        await catalog.List.RefreshAsync(CancellationToken.None);
        var before = catalog.Count;
        catalog.Driver.Account = static (_, _) => Task.FromResult(new AccountReport(AccountState.Ready, 0) { Usage = [new(Weekly, Some, Reset, IsForAll: true)] });
        await catalog.List.CheckAsync(CancellationToken.None);
        await catalog.List.CheckAsync(CancellationToken.None);
        catalog.Driver.Account = static (_, _) => Task.FromResult(default(AccountReport));
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Count).IsEqualTo(before + 1);
        await catalog.List.RefreshAsync(CancellationToken.None);
        await Assert.That(catalog.Current[0].Usage[0].Percent).IsEqualTo(Some);
    }

    /// <summary>The ring shows the limit that ends first, but not the one of a single model.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RingShowsTheTightestLimit()
    {
        var usage = Show(_now, new("5 hours", 1, 0, IsForAll: true), new(Weekly, Some, Reset, IsForAll: true), new("Weekly · Fable", UsageWindow.Full, Reset, IsForAll: false));
        await Assert.That(usage.Percent).IsEqualTo(Some);
        await Assert.That(usage.Angle).IsEqualTo(SomeDegrees);
        await Assert.That(usage.IsHigh || usage.IsVeryHigh).IsFalse();
        var time = DateTimeOffset.FromUnixTimeSeconds(Reset).ToLocalTime().ToString($"ddd {CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern}", CultureInfo.CurrentCulture);
        await Assert.That(usage.Details).Contains($"5 hours: 1% used, 99% left\nWeekly: 65% used, 35% left\nResets {time}\n");
        await Assert.That(Show(_now, new UsageWindow("Weekly · Fable", Some, 0, IsForAll: false)).Percent).IsEqualTo(Some);
    }

    /// <summary>The ring changes its color when little is left.</summary>
    /// <param name="percent">The used part.</param>
    /// <param name="isHigh">Whether it warns.</param>
    /// <param name="isVeryHigh">Whether little is left.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(74, false, false)]
    [Arguments(75, true, false)]
    [Arguments(90, false, true)]
    [Arguments(100, false, true)]
    internal async Task RingWarns(int percent, bool isHigh, bool isVeryHigh)
    {
        var usage = Show(_now, new UsageWindow(Weekly, percent, 0, IsForAll: true));
        await Assert.That((usage.IsHigh, usage.IsVeryHigh)).IsEqualTo((isHigh, isVeryHigh));
    }

    /// <summary>A number from before the reset and a missing one are shown as unknown, never as a guess.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingUsageIsNotGuessed()
    {
        var usage = Show(_now.AddHours(1), new UsageWindow(Weekly, Some, Reset, IsForAll: true));
        await Assert.That(usage.IsShown).IsTrue();
        await Assert.That(usage.IsKnown).IsFalse();
        await Assert.That(usage.Details).IsEqualTo(UsageViewModel.Unknown);
        await Assert.That(Show(_now).IsKnown).IsFalse();
        usage.Update(Create([]), isOnline: false, _now);
        await Assert.That(usage.IsShown).IsFalse();
    }

    /// <summary>Puts a report into an answer, as the agents do.</summary>
    /// <param name="report">The report.</param>
    /// <returns>A cursor on the report.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static JsonCursor Parse(string report) => new JsonCursor(Encoding.UTF8.GetBytes($$"""{"limits":{{report}}}"""))["limits"u8];

    /// <summary>Shows limits.</summary>
    /// <param name="now">The time.</param>
    /// <param name="windows">The limits.</param>
    /// <returns>What the user sees.</returns>
    private static UsageViewModel Show(DateTimeOffset now, params UsageWindow[] windows)
    {
        var usage = new UsageViewModel();
        usage.Update(Create(windows), isOnline: true, now);
        return usage;
    }

    /// <summary>Describes an agent with limits.</summary>
    /// <param name="windows">The limits.</param>
    /// <returns>The agent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static AgentInstallation Create(UsageWindow[] windows) => new("id", AgentKind.Codex, Name, "1", string.Empty, [], default) { Usage = windows };

    /// <summary>Writes limits as text.</summary>
    /// <param name="windows">The limits.</param>
    /// <returns>The text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Describe(UsageWindow[]? windows) => windows is null
        ? "unknown"
        : string.Join(", ", Array.ConvertAll(windows, static window => $"{window.Name} {window.Percent} {window.ResetsAt} {window.IsForAll}"));
}
