// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using ReactiveUI.Primitives;

namespace AgentGrid.Tests;

/// <summary>Tests how a host keeps the list of its agents right. No test starts an agent.</summary>
internal sealed class CatalogTests
{
    /// <summary>An agent that works.</summary>
    private const string Good = "Good";

    /// <summary>An agent that has a problem.</summary>
    private const string Bad = "Bad";

    /// <summary>The name of a host.</summary>
    private const string Host = "North";

    /// <summary>What the broken agent says.</summary>
    private const string Broken = "It is broken.";

    /// <summary>The version after an update.</summary>
    private const string NewVersion = "1.1.0";

    /// <summary>The command for an update.</summary>
    private const string UpdateCommand = "update it";

    /// <summary>How often a slow agent is asked.</summary>
    private const int MaxProbes = 3;

    /// <summary>How long an agent may think in a test of a silent one.</summary>
    private static readonly TimeSpan _shortPatience = TimeSpan.FromMilliseconds(20);

    /// <summary>Both agents.</summary>
    private static readonly string[] _both = [Good, Bad];

    /// <summary>The regular check only asks for the accounts of agents that work, and gives a broken one another chance.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CheckAsksNoMoreThanNeeded()
    {
        using var catalog = new TestCatalog(new() { BeforeProbe = FailBad(new InvalidOperationException(Broken)) }, _both);
        await catalog.List.RefreshAsync(CancellationToken.None);
        await Assert.That(catalog.Driver.Probed).IsEquivalentTo(_both);
        await Assert.That(catalog.Driver.Checked).IsEmpty();
        await Assert.That(catalog.Find(Bad).Problem).IsEqualTo(Broken);

        catalog.Driver.Clear();
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Driver.Checked).IsEquivalentTo([Good]);
        await Assert.That(catalog.Driver.Probed).IsEquivalentTo([Bad]);

        catalog.Driver.BeforeProbe = static (_, _) => Task.CompletedTask;
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Find(Bad).IsUsable).IsTrue();

        catalog.Driver.Clear();
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Driver.Checked).IsEquivalentTo(_both);
        await Assert.That(catalog.Driver.Probed).IsEmpty();
    }

    /// <summary>The masters only hear of a check when it found something new.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CheckPublishesOnlyNews()
    {
        using var catalog = new TestCatalog(new() { BeforeProbe = FailBad(new InvalidOperationException(Broken)) }, _both);
        await catalog.List.RefreshAsync(CancellationToken.None);
        var before = catalog.Count;
        await catalog.List.CheckAsync(CancellationToken.None);
        catalog.Driver.Account = Report(AccountState.Ready);
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Count).IsEqualTo(before);

        catalog.Driver.Account = Report(AccountState.NoCredits);
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Count).IsEqualTo(before + 1);
        await Assert.That(catalog.Find(Good).Account).IsEqualTo(AccountState.NoCredits);
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Count).IsEqualTo(before + 1);

        catalog.Driver.BeforeProbe = FailBad(new InvalidOperationException("It is broken in another way."));
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Count).IsEqualTo(before + 1 + 1);
        await Assert.That(catalog.Find(Bad).Problem).Contains("another way");
        await Assert.That(catalog.Find(Good).Account).IsEqualTo(AccountState.NoCredits);
    }

    /// <summary>An agent that was installed, updated or removed makes the host look at all agents again.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ChangedAgentsAreFound()
    {
        using var catalog = new TestCatalog(new(), [Good]);
        await catalog.List.RefreshAsync(CancellationToken.None);
        await CheckAsync(catalog, []);

        catalog.SetAgents(_both);
        await CheckAsync(catalog, _both);
        await Assert.That(catalog.Find(Bad).IsUsable).IsTrue();
        await CheckAsync(catalog, []);

        catalog.Driver.Version = NewVersion;
        catalog.Replace(Good);
        await CheckAsync(catalog, _both);
        await Assert.That(catalog.Find(Good).Version).IsEqualTo(NewVersion);
        await CheckAsync(catalog, []);

        catalog.SetAgents(Good);
        await CheckAsync(catalog, [Good]);
        await Assert.That(catalog.Current).HasSingleItem();
    }

    /// <summary>An agent that breaks in a way that nobody expected is listed with its problem. The others stay as they are.</summary>
    /// <param name="type">What goes wrong.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(typeof(InvalidDataException))]
    [Arguments(typeof(UnauthorizedAccessException))]
    [Arguments(typeof(NotSupportedException))]
    [Arguments(typeof(FormatException))]
    internal async Task BrokenAgentDoesNotStopTheOthers(Type type)
    {
        var problem = (Exception)Activator.CreateInstance(type, Broken)!;
        using var catalog = new TestCatalog(new() { BeforeProbe = FailBad(problem) }, _both);
        await catalog.List.RefreshAsync(CancellationToken.None);
        await Assert.That(catalog.Find(Good).IsUsable).IsTrue();
        await Assert.That(catalog.Find(Bad).Problem).IsEqualTo(Broken);

        catalog.Driver.BeforeProbe = static (_, _) => Task.CompletedTask;
        await catalog.List.CheckAsync(CancellationToken.None);
        catalog.Driver.Account = (agent, _) => agent.Name == Bad ? Task.FromException<AccountReport>(problem) : Task.FromResult(new AccountReport(AccountState.NoCredits, 0));
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Find(Good).Account).IsEqualTo(AccountState.NoCredits);
        await Assert.That(catalog.Find(Bad).IsUsable).IsTrue();
        await Assert.That(catalog.Find(Bad).Account).IsEqualTo(AccountState.Unknown);
    }

    /// <summary>An agent that was saved without a program does not keep the host from finding the others.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentWithoutAProgramIsListed()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        store.SaveSettings(new() { DefaultFolder = folder.Path, Agents = [new() { Kind = AgentKind.Claude, Name = Bad }, new() { Kind = AgentKind.Claude, Name = Good, Path = Good }] });
        var driver = new CatalogDriver { BeforeProbe = FailBad(new InvalidOperationException(Broken)) };
        using var catalog = new AgentCatalog(store, new(store), [driver], TimeProvider.System);
        AgentInstallation[] found = [];
        using var subscription = catalog.Installations.Subscribe(value => found = value);
        await catalog.RefreshAsync(CancellationToken.None);
        driver.Clear();
        await catalog.CheckAsync(CancellationToken.None);
        await Assert.That(Array.ConvertAll(found, static agent => agent.IsUsable)).IsEquivalentTo([false, true]);
        await Assert.That(driver.Checked).IsEquivalentTo([Good]);
    }

    /// <summary>An agent that thinks for long does not keep the answers of the others from the masters.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SlowAgentDoesNotHoldUpTheOthers()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var catalog = new TestCatalog(new() { BeforeProbe = (agent, _) => agent.Name == Bad ? release.Task : Task.CompletedTask }, _both);
        var refresh = catalog.List.RefreshAsync(CancellationToken.None);
        await Wait.UntilAsync(() => catalog.Current.Length > 0 && catalog.Find(Good).IsUsable);
        await Assert.That(catalog.Find(Bad).Problem).IsEqualTo(AgentInstallation.Checking);
        await Assert.That(refresh.IsCompleted).IsFalse();
        release.SetResult();
        await refresh;
        await Assert.That(catalog.Find(Bad).IsUsable).IsTrue();

        var answer = new TaskCompletionSource<AccountReport>(TaskCreationOptions.RunContinuationsAsynchronously);
        catalog.Driver.Account = (agent, _) => agent.Name == Bad ? answer.Task : Task.FromResult(new AccountReport(AccountState.NoCredits, 0));
        var check = catalog.List.CheckAsync(CancellationToken.None);
        await Wait.UntilAsync(() => catalog.Find(Good).Account == AccountState.NoCredits);
        await Assert.That(check.IsCompleted).IsFalse();
        answer.SetResult(new(AccountState.NoCredits, 0));
        await check;
        await Assert.That(catalog.Find(Bad).Account).IsEqualTo(AccountState.NoCredits);
    }

    /// <summary>An agent that never answers gets three chances. A check that gets no answer changes nothing.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SilentAgentIsGivenUp()
    {
        using var catalog = new TestCatalog(new() { BeforeProbe = WaitForeverAsync }, [Bad], patience: _shortPatience);
        await catalog.List.RefreshAsync(CancellationToken.None);
        await Assert.That(catalog.Find(Bad).Problem).Contains("did not answer in time");
        await Assert.That(catalog.Driver.Probed.Count).IsEqualTo(MaxProbes);

        catalog.Driver.BeforeProbe = static (_, _) => Task.CompletedTask;
        await catalog.List.CheckAsync(CancellationToken.None);
        catalog.Driver.Account = static async (agent, token) =>
        {
            await WaitForeverAsync(agent, token).ConfigureAwait(false);
            return new(AccountState.NoCredits, 0);
        };
        var before = catalog.Count;
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Find(Bad).IsUsable).IsTrue();
        await Assert.That(catalog.Count).IsEqualTo(before);
    }

    /// <summary>An answer with gaps does not take away what the agent said before, and the next check asks for everything again.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task GapsAreFilled()
    {
        const string Effort = "high";
        var driver = new CatalogDriver();
        var full = driver.Models[0] with { FullId = "one", DefaultEffort = Effort, HasUltracode = true };
        var other = full with { Id = "other", FullId = "two" };
        driver.Offer(isPartial: false, full, other);
        using var catalog = new TestCatalog(driver, [Good]);
        await catalog.List.RefreshAsync(CancellationToken.None);

        // The second model is another one behind the same name, so nobody knows its details.
        var gap = full with { DefaultEffort = string.Empty, HasUltracode = false };
        driver.Offer(isPartial: true, gap, gap with { Id = other.Id, FullId = "three" });
        await catalog.List.RefreshAsync(CancellationToken.None);
        await Assert.That(catalog.Find(Good).Models[0]).IsEqualTo(full);
        await Assert.That(catalog.Find(Good).Models[1].HasUltracode).IsFalse();

        driver.Offer(isPartial: false, full, other);
        driver.Clear();
        await catalog.List.CheckAsync(CancellationToken.None);
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Find(Good).Models[1]).IsEqualTo(other);
        await Assert.That(driver.Probed).HasSingleItem();
        await Assert.That(driver.Checked).HasSingleItem();
    }

    /// <summary>A master that leaves during its search does not leave agents behind that nobody asks.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SearchGoesOnWithoutItsMaster()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var catalog = new TestCatalog(new() { BeforeProbe = (_, token) => release.Task.WaitAsync(token) }, [Good]);
        using var master = new CancellationTokenSource();
        var search = catalog.List.FindAsync(master.Token);
        await Wait.UntilAsync(() => !catalog.Driver.Probed.IsEmpty);
        await master.CancelAsync();
        await Assert.That(async () => await search).Throws<OperationCanceledException>();
        release.SetResult();
        await Wait.UntilAsync(() => catalog.Find(Good).IsUsable);
    }

    /// <summary>A host that stops does not wait for its agents, and does not call them broken.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StopEndsTheSearch()
    {
        using var catalog = new TestCatalog(new() { BeforeProbe = WaitForeverAsync }, [Bad]);
        using var stop = new CancellationTokenSource();
        var refresh = catalog.List.RefreshAsync(stop.Token);
        await Wait.UntilAsync(() => !catalog.Driver.Probed.IsEmpty);
        await stop.CancelAsync();
        await Assert.That(async () => await refresh).Throws<OperationCanceledException>();
        await Assert.That(catalog.Find(Bad).Problem).IsEqualTo(AgentInstallation.Checking);
    }

    /// <summary>A newer version is published with its command after the agents, and is gone as soon as somebody has installed it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewVersionIsShownUntilItIsInstalled()
    {
        var asked = new List<string>();
        var shown = new List<string>();
        TestCatalog? catalog = null;
        catalog = new(
            new(),
            [Good],
            (agent, version, _) =>
            {
                asked.Add($"{agent.Name} {version}");
                shown.Add(catalog!.Find(Good).NewVersion);
                return Task.FromResult(version == NewVersion ? AgentUpdate.None : new AgentUpdate(NewVersion, UpdateCommand));
            });
        using var owned = catalog;
        await catalog.List.RefreshAsync(CancellationToken.None);
        await Assert.That(catalog.Find(Good).NewVersion).IsEqualTo(NewVersion);
        await Assert.That(catalog.Find(Good).UpdateCommand).IsEqualTo(UpdateCommand);
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(asked).IsEquivalentTo([$"{Good} 1.0.0"]);

        catalog.Driver.Version = NewVersion;
        catalog.Replace(Good);
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(asked).IsEquivalentTo([$"{Good} 1.0.0", $"{Good} {NewVersion}"]);
        await Assert.That(shown).IsEquivalentTo([string.Empty, string.Empty]);
        await Assert.That(catalog.Find(Good).NewVersion).IsEmpty();
        await Assert.That(catalog.Find(Good).UpdateCommand).IsEmpty();
    }

    /// <summary>A master that lets a host look for agents gets the answer after the new list.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AnswerComesAfterTheNewList()
    {
        var driver = new CatalogDriver();
        await using var node = new CatalogNode(driver, Host, [Good]);
        await node.Master.ReadyAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        driver.Clear();
        driver.BeforeProbe = (_, _) => release.Task;
        driver.Version = NewVersion;
        var search = HostCalls.FindAgentsAsync(node.Master.Link, CancellationToken.None);
        await Wait.UntilAsync(() => !driver.Probed.IsEmpty);
        await Assert.That(search.IsCompleted).IsFalse();
        await Assert.That(node.Master.Catalog[0].Version).IsNotEqualTo(NewVersion);
        release.SetResult();
        await search;
        await Assert.That(node.Master.Catalog[0].Version).IsEqualTo(NewVersion);
    }

    /// <summary>Another host that a master introduced cannot make this one look for agents.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OnlyMastersLetAHostLookForAgents()
    {
        const string Seed = "seed";
        var driver = new CatalogDriver();
        await using var node = new CatalogNode(driver, Host, [Good]);
        await node.Master.ReadyAsync();
        var other = new GridHost(Guid.NewGuid(), "South", ["127.0.0.1"], 1, "none");
        _ = node.Master.Link.SetGrid(GridPlanner.CreateFor(node.Host.HostId, [node.Host, other], Seed));
        await using var peer = new TestMaster(node.Endpoint with { Token = GridPlanner.CreateFor(other.HostId, [node.Host, other], Seed)[0].Token });
        await peer.ReadyAsync();
        driver.Clear();
        await Assert.That(async () => await HostCalls.FindAgentsAsync(peer.Link, CancellationToken.None)).Throws<InvalidOperationException>().WithMessageContaining(HostCalls.UnknownCall);
        await Assert.That(driver.Probed).IsEmpty();
    }

    /// <summary>A master that waits for an answer hears of every problem, also of one that looks as if somebody had stopped the work, such as a download that takes too long.</summary>
    /// <param name="type">What goes wrong.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(typeof(TaskCanceledException))]
    [Arguments(typeof(NotSupportedException))]
    internal async Task CallerHearsOfEveryProblem(Type type)
    {
        var problem = (Exception)Activator.CreateInstance(type, Broken)!;
        await using var node = new CatalogNode(new(), Host, [Good], (_, _) => Task.FromException(problem));
        await node.Master.ReadyAsync();
        await Assert.That(async () => await HostCalls.InstallAsync(node.Master.Link, AgentKind.Grok, CancellationToken.None).WaitAsync(Wait.Patience))
            .Throws<InvalidOperationException>().WithMessageContaining(Broken);
    }

    /// <summary>Makes the broken agent fail.</summary>
    /// <param name="problem">What goes wrong.</param>
    /// <returns>What happens before an agent answers.</returns>
    private static Func<AgentSpec, CancellationToken, Task> FailBad(Exception problem) => (agent, _) => agent.Name == Bad ? Task.FromException(problem) : Task.CompletedTask;

    /// <summary>Lets every agent say the same about its account.</summary>
    /// <param name="state">What it says.</param>
    /// <returns>The answer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Func<AgentSpec, CancellationToken, Task<AccountReport>> Report(AccountState state) => (_, _) => Task.FromResult(new AccountReport(state, 0));

    /// <summary>Plays an agent that does not answer.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>A task that ends when nobody wants the answer any more.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task WaitForeverAsync(AgentSpec agent, CancellationToken cancellationToken) => Task.Delay(Timeout.Infinite, cancellationToken);

    /// <summary>Runs the regular check.</summary>
    /// <param name="catalog">The list.</param>
    /// <param name="probed">The agents that have to be asked for everything.</param>
    /// <returns>A task that ends after the check.</returns>
    private static async Task CheckAsync(TestCatalog catalog, string[] probed)
    {
        catalog.Driver.Clear();
        await catalog.List.CheckAsync(CancellationToken.None);
        await Assert.That(catalog.Driver.Probed).IsEquivalentTo(probed);
    }
}
