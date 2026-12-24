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
