// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using ReactiveUI.Primitives;

namespace AgentGrid.Tests;

/// <summary>Tests how AgentGrid notices that an account has no usage left, and when it uses the account again.</summary>
internal sealed class AccountTests
{
    /// <summary>A time that the samples give.</summary>
    private const long Reset = 1_900_000_000;

    /// <summary>The name of an agent.</summary>
    private const string Agent = "Agent";

    /// <summary>How long the word of the user counts more than the one of the agent.</summary>
    private static readonly TimeSpan _belief = TimeSpan.FromMinutes(6);

    /// <summary>The words of agents tell credits, limits and other failures apart.</summary>
    /// <param name="message">What the agent said.</param>
    /// <param name="state">What it means.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("Credit balance is too low", AccountState.NoCredits)]
    [Arguments("You exceeded your current quota (insufficient_quota)", AccountState.NoCredits)]
    [Arguments("You've hit your monthly spend limit", AccountState.NoCredits)]
    [Arguments("You've hit your weekly limit - resets Mon 9am", AccountState.UsedUpForNow)]
    [Arguments("You have exceeded your premium request allowance", AccountState.UsedUpForNow)]
    [Arguments("Server is temporarily limiting requests (not your usage limit) - rate limited", AccountState.Unknown)]
    [Arguments("Disk quota exceeded", AccountState.Unknown)]
    [Arguments("Quota exceeded (os error 122)", AccountState.Unknown)]
    [Arguments("The file was not found", AccountState.Unknown)]
    internal async Task WordsAreUnderstood(string message, AccountState state) => await Assert.That(UsageWords.Read(message)).IsEqualTo(state);

    /// <summary>The report of Claude Code says whether the account can be used and until when it cannot.</summary>
    /// <param name="report">The report.</param>
    /// <param name="state">What it means.</param>
    /// <param name="resetsAt">When the account has usage again.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"status":"allowed_warning","resetsAt":1900000000}""", AccountState.Unknown, 0)]
    [Arguments("""{"status":"rejected","resetsAt":1900000000}""", AccountState.UsedUp, Reset)]
    [Arguments("""{"status":"rejected"}""", AccountState.UsedUpForNow, 0)]
    [Arguments("""{"status":"rejected","errorCode":"credits_required"}""", AccountState.UsedUpForNow, 0)]
    [Arguments("""{"status":"rejected","resetsAt":1900000000,"isUsingOverage":true}""", AccountState.Unknown, 0)]
    internal async Task ClaudeIsUnderstood(string report, AccountState state, long resetsAt)
    {
        var watch = new LimitWatch();
        watch.ReadClaude(new(Encoding.UTF8.GetBytes(report)));
        await CheckAsync(watch, state, resetsAt);
    }

    /// <summary>The report of Codex counts credits, and only its own word makes an account ready.</summary>
    /// <param name="report">The report.</param>
    /// <param name="state">What it means.</param>
    /// <param name="resetsAt">When the account has usage again.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"rateLimits":{"primary":{"usedPercent":40,"resetsAt":1900000000}}}""", AccountState.Unknown, 0)]
    [Arguments("""{"rateLimits":{"primary":{"usedPercent":40,"resetsAt":1900000000}},"ordinaryUsageAllowed":true}""", AccountState.Ready, 0)]
    [Arguments("""{"rateLimits":{"primary":{"usedPercent":100,"resetsAt":1900000000}},"ordinaryUsageAllowed":false}""", AccountState.UsedUp, Reset)]
    [Arguments("""{"rateLimits":{"primary":{"usedPercent":20},"secondary":{"usedPercent":100,"resetsAt":1900000000}}}""", AccountState.UsedUp, Reset)]
    [Arguments("""{"rateLimits":{"primary":{"usedPercent":100,"resetsAt":1900000000},"credits":{"hasCredits":true}},"ordinaryUsageAllowed":false}""", AccountState.Ready, 0)]
    [Arguments("""{"rateLimits":{"rateLimitReachedType":"rate_limit_reached","primary":{"usedPercent":100},"credits":{"hasCredits":true}}}""", AccountState.Unknown, 0)]
    [Arguments("""{"rateLimits":{"spendControlReached":true,"credits":{"hasCredits":true}},"ordinaryUsageAllowed":true}""", AccountState.UsedUpForNow, 0)]
    [Arguments("""{"rateLimits":{"rateLimitReachedType":"workspace_owner_credits_depleted","primary":{"usedPercent":100,"resetsAt":1900000000}}}""", AccountState.NoCredits, 0)]
    [Arguments("""{"rateLimits":{},"ordinaryUsageAllowed":false}""", AccountState.UsedUpForNow, 0)]
    internal async Task CodexIsUnderstood(string report, AccountState state, long resetsAt)
    {
        var watch = new LimitWatch();
        var bytes = Encoding.UTF8.GetBytes(report);
        watch.ReadCodex(new JsonCursor(bytes)["rateLimits"u8]);
        watch.ReadCodexPermission(new JsonCursor(bytes)["ordinaryUsageAllowed"u8]);
        await CheckAsync(watch, state, resetsAt);
    }

    /// <summary>During a turn Codex only says what has changed, so what it said before stays right.</summary>
    /// <param name="first">The first report.</param>
    /// <param name="second">The next one.</param>
    /// <param name="state">What both mean.</param>
    /// <param name="resetsAt">When the account has usage again.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("""{"credits":{"hasCredits":true}}""", """{"primary":{"usedPercent":100,"resetsAt":1900000000},"credits":null}""", AccountState.Unknown, 0)]
    [Arguments("""{"secondary":{"usedPercent":100,"resetsAt":1900000000}}""", """{"primary":{"usedPercent":30},"secondary":null}""", AccountState.UsedUp, Reset)]
    [Arguments("""{"primary":{"usedPercent":100,"resetsAt":1900000000}}""", """{"primary":{"usedPercent":1}}""", AccountState.Unknown, 0)]
    [Arguments("""{"rateLimitReachedType":"rate_limit_reached"}""", """{"primary":{"usedPercent":1}}""", AccountState.Unknown, 0)]
    [Arguments("""{"rateLimitReachedType":"workspace_owner_credits_depleted"}""", """{"primary":{"usedPercent":1}}""", AccountState.NoCredits, 0)]
    [Arguments("""{"spendControlReached":true}""", """{"spendControlReached":false,"primary":{"usedPercent":1}}""", AccountState.Unknown, 0)]
    internal async Task CodexReportsAreMerged(string first, string second, AccountState state, long resetsAt)
    {
        var watch = new LimitWatch();
        watch.ReadCodex(new(Encoding.UTF8.GetBytes(first)));
        watch.ReadCodex(new(Encoding.UTF8.GetBytes(second)));
        await CheckAsync(watch, state, resetsAt);
    }

    /// <summary>A failed turn says what the user has to do, and a time that the agent gave beats its words.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FailedTurnNamesTheReason()
    {
        var watch = new LimitWatch();
        await Assert.That(watch.Fail("It crashed.").Reason).IsNotEqualTo(RunFailure.UsageLimit);
        await Assert.That(watch.Fail("Credit balance is too low").Account).IsEqualTo(AccountState.NoCredits);
        await Assert.That(watch.Fail("It stopped.", AccountState.UsedUpForNow).Reason).IsEqualTo(RunFailure.UsageLimit);
        watch.ReadClaude(new("""{"status":"rejected","resetsAt":1900000000}"""u8));
        var outcome = watch.Fail("Usage credits ran out");
        await Assert.That(outcome.Account).IsEqualTo(AccountState.UsedUp);
        await Assert.That(outcome.ResetsAt).IsEqualTo(Reset);
        await Assert.That(watch.Fail("Server is temporarily limiting requests (not your usage limit)").Reason).IsNotEqualTo(RunFailure.UsageLimit);
    }

    /// <summary>An account without credits waits a day for its user, even after a restart, and one with a limit comes back sooner.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AccountsAreRemembered()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        LocalAgent[] agents = [new() { Kind = AgentKind.Claude, Path = "one" }, new() { Kind = AgentKind.Codex, Path = "two" }];
        store.SaveSettings(new() { DefaultFolder = folder.Path, Agents = agents });
        var time = new ManualTime();
        AgentInstallation[] found = [];
        using (var catalog = Create(store, time))
        {
            await catalog.RefreshAsync(CancellationToken.None);
            using var subscription = catalog.Installations.Subscribe(value => found = value);
            catalog.SetLimited(found[0].Id, AccountState.NoCredits, 0);
            catalog.SetLimited(found[1].Id, AccountState.UsedUpForNow, 0);
        }

        using var restarted = Create(store, time);
        await restarted.RefreshAsync(CancellationToken.None);
        using var second = restarted.Installations.Subscribe(value => found = value);
        await Assert.That(found[0].Account).IsEqualTo(AccountState.NoCredits);
        await Assert.That(found[1].Account).IsEqualTo(AccountState.UsedUpForNow);

        time.Advance(TimeSpan.FromHours(1));
        restarted.ReleaseLimits();
        await Assert.That(found[0].IsAvailable(time.GetUtcNow())).IsFalse();
        await Assert.That(found[1].IsAvailable(time.GetUtcNow())).IsTrue();
        restarted.UseAgain(found[0].Id);
        await Assert.That(found[0].IsAvailable(time.GetUtcNow())).IsTrue();
        await Assert.That(store.LoadAccounts()).IsEmpty();

        restarted.SetLimited(found[0].Id, AccountState.NoCredits, 0);
        time.Advance(TimeSpan.FromDays(1));
        restarted.ReleaseLimits();
        await Assert.That(found[0].Account).IsEqualTo(AccountState.Unknown);
    }

    /// <summary>An agent that is not sure about its account does not end a limit that a run has found.</summary>
    /// <param name="state">What the run has found.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(AccountState.NoCredits)]
    [Arguments(AccountState.UsedUp)]
    [Arguments(AccountState.UsedUpForNow)]
    internal async Task UnsureCheckKeepsTheLimit(AccountState state)
    {
        using var catalog = new TestCatalog(new(), [Agent]);
        await catalog.List.RefreshAsync(CancellationToken.None);
        catalog.List.SetLimited(catalog.Current[0].Id, state, state == AccountState.UsedUp ? Reset : 0);
        var until = catalog.Current[0].LimitedUntil;
        catalog.Time.Advance(TimeSpan.FromMinutes(1));

        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Driver.Checked).HasSingleItem();
        await Assert.That(catalog.Current[0].Account).IsEqualTo(state);
        await catalog.List.RefreshAsync(CancellationToken.None);
        await Assert.That(catalog.Current[0].Account).IsEqualTo(state);
        await Assert.That(catalog.Current[0].LimitedUntil).IsEqualTo(until);
    }

    /// <summary>The user knows first that an account was topped up. The agent can say something else for a while, but not for good.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UserIsBelievedForAWhile()
    {
        using var catalog = new TestCatalog(new() { Account = static (_, _) => Task.FromResult(new AccountReport(AccountState.NoCredits, 0)) }, [Agent]);
        await catalog.List.RefreshAsync(CancellationToken.None);
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Current[0].Account).IsEqualTo(AccountState.NoCredits);

        catalog.List.UseAgain(catalog.Current[0].Id);
        await catalog.List.CheckAsync(CancellationToken.None);
        catalog.Time.Advance(_belief - TimeSpan.FromSeconds(1));
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Current[0].IsAvailable(catalog.Time.GetUtcNow())).IsTrue();
        await Assert.That(catalog.Current[0].Account).IsEqualTo(AccountState.Unknown);

        catalog.Time.Advance(TimeSpan.FromSeconds(1));
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Current[0].Account).IsEqualTo(AccountState.NoCredits);

        // A run that fails knows it better than the user.
        catalog.List.UseAgain(catalog.Current[0].Id);
        catalog.List.SetLimited(catalog.Current[0].Id, AccountState.NoCredits, 0);
        await Assert.That(catalog.Current[0].Account).IsEqualTo(AccountState.NoCredits);
    }

    /// <summary>An agent that says that its account has usage ends the limit. Copilot does not know its short limits, so it cannot end those.</summary>
    /// <param name="kind">The product.</param>
    /// <param name="state">What a run has found.</param>
    /// <param name="expected">What is left of it after the check.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(AgentKind.Codex, AccountState.UsedUpForNow, AccountState.Unknown)]
    [Arguments(AgentKind.Codex, AccountState.UsedUp, AccountState.Unknown)]
    [Arguments(AgentKind.Codex, AccountState.NoCredits, AccountState.Unknown)]
    [Arguments(AgentKind.Copilot, AccountState.UsedUpForNow, AccountState.UsedUpForNow)]
    [Arguments(AgentKind.Copilot, AccountState.UsedUp, AccountState.Unknown)]
    [Arguments(AgentKind.Copilot, AccountState.NoCredits, AccountState.Unknown)]
    internal async Task ReadyAccountIsUsedAgain(AgentKind kind, AccountState state, AccountState expected)
    {
        var driver = new CatalogDriver { Kind = kind, Account = static (_, _) => Task.FromResult(new AccountReport(AccountState.Ready, 0)) };
        using var catalog = new TestCatalog(driver, [Agent]);
        await catalog.List.RefreshAsync(CancellationToken.None);
        catalog.List.SetLimited(catalog.Current[0].Id, state, state == AccountState.UsedUp ? Reset : 0);
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Current[0].Account).IsEqualTo(expected);
        await Assert.That(catalog.Current[0].IsAvailable(catalog.Time.GetUtcNow())).IsEqualTo(expected == AccountState.Unknown);
        await Assert.That(catalog.Store.LoadAccounts().Count).IsEqualTo(expected == AccountState.Unknown ? 0 : 1);
    }

    /// <summary>A limit that a check has found is still known after a restart, with its time, and an ended one does not come back.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FoundLimitSurvivesARestart()
    {
        using var catalog = new TestCatalog(new() { Account = static (_, _) => Task.FromResult(new AccountReport(AccountState.UsedUp, Reset)) }, [Agent]);
        await catalog.List.RefreshAsync(CancellationToken.None);
        await catalog.List.CheckAsync(CancellationToken.None);
        catalog.Driver.Account = static (_, _) => Task.FromResult(default(AccountReport));
        catalog.Restart();
        await catalog.List.RefreshAsync(CancellationToken.None);
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Current[0].Account).IsEqualTo(AccountState.UsedUp);
        await Assert.That(catalog.Current[0].LimitedUntil).IsEqualTo(DateTimeOffset.FromUnixTimeSeconds(Reset));

        catalog.List.UseAgain(catalog.Current[0].Id);
        catalog.Restart();
        await catalog.List.RefreshAsync(CancellationToken.None);
        await Assert.That(catalog.Current[0].Account).IsEqualTo(AccountState.Unknown);
    }

    /// <summary>Checks what a watch knows.</summary>
    /// <param name="watch">The watch.</param>
    /// <param name="state">The expected state.</param>
    /// <param name="resetsAt">The expected time.</param>
    /// <returns>A task that ends after the check.</returns>
    private static async Task CheckAsync(LimitWatch watch, AccountState state, long resetsAt)
    {
        await Assert.That(watch.State).IsEqualTo(state);
        await Assert.That(watch.ResetsAt).IsEqualTo(resetsAt);
    }

    /// <summary>Creates a list of two agents.</summary>
    /// <param name="store">The node's folder.</param>
    /// <param name="time">The clock.</param>
    /// <returns>The list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static AgentCatalog Create(NodeStore store, TimeProvider time) =>
        new(store, new(store), [new GuideDriver(AgentKind.Claude, Task.CompletedTask), new GuideDriver(AgentKind.Codex, Task.CompletedTask)], time);
}
