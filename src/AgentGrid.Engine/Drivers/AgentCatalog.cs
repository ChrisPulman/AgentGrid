// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Engine.Drivers;

/// <summary>Knows the agents installed on this node and publishes what they offer.</summary>
/// <param name="store">The node's folder.</param>
/// <param name="settings">The owner's settings.</param>
/// <param name="drivers">The supported products.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="findUpdate">Finds a newer version of an agent, or null to leave that out.</param>
/// <param name="patience">How long an agent may take to answer, or null for the usual time.</param>
internal sealed class AgentCatalog(
    NodeStore store,
    OwnerSettings settings,
    IAgentDriver[] drivers,
    TimeProvider timeProvider,
    Func<AgentSpec, string, CancellationToken, Task<AgentUpdate>>? findUpdate = null,
    TimeSpan? patience = null) : IDisposable
{
    /// <summary>How often a slow agent is asked. Its first start after a restart of the host can take long.</summary>
    private const int MaxProbes = 3;

    /// <summary>The problem of an agent that is too slow.</summary>
    private const string NoAnswer = "The agent did not answer in time.";

    /// <summary>How long an agent may take to answer. The first start after an update can be slow.</summary>
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(45);

    /// <summary>Allows one refresh at a time.</summary>
    private readonly SemaphoreSlim _refreshing = new(1, 1);

    /// <summary>Ends the searches with the host.</summary>
    private readonly CancellationTokenSource _stop = new();

    /// <summary>Guards the published list.</summary>
    private readonly Lock _publishing = new();

    /// <summary>The accounts that are used up. The lock of the published list guards them.</summary>
    private readonly AgentAccounts _accounts = new(store, timeProvider);

    /// <summary>The newer versions of the agents. The lock of the published list guards them.</summary>
    private readonly Dictionary<string, AgentUpdate> _updates = [];

    /// <summary>The agents that get a newer version now. The lock of the published list guards them.</summary>
    private readonly HashSet<string> _updating = [];

    /// <summary>How much of the limits of each account is used.</summary>
    private readonly Dictionary<string, UsageWindow[]> _usage = [];

    /// <summary>When the programs of the agents were changed.</summary>
    private readonly Dictionary<string, DateTime> _changes = [];

    /// <summary>Which MCP servers worked in the last run of each agent.</summary>
    private readonly ConcurrentDictionary<string, Dictionary<string, bool>> _servers = [];

    /// <summary>What the agents offer.</summary>
    private readonly StateSignal<AgentInstallation[]> _installations = new([]);

    /// <summary>How to launch the agents.</summary>
    private volatile IReadOnlyList<AgentSpec> _agents = [];

    /// <summary>Gets what the agents offer.</summary>
    public IObservable<AgentInstallation[]> Installations => _installations;

    /// <summary>Gets the current inventory for collision checks at launch.</summary>
    internal AgentInstallation[] Inventory => _installations.Value;

    /// <inheritdoc/>
    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        _installations.Dispose();
        _refreshing.Dispose();
    }

    /// <summary>Checks whether an agent can work now.</summary>
    /// <param name="installationId">The agent.</param>
    /// <returns>Whether it can, or <see langword="null"/> while the host still looks for its agents.</returns>
    internal bool? IsReady(string installationId)
    {
        var agents = _installations.Value;
        var agent = Array.Find(agents, item => item.Id == installationId);
        return agents.Length == 0 || agent?.Problem == AgentInstallation.Checking ? null : agent is { IsUsable: true };
    }

    /// <summary>Looks for agents because a master wants it. The search goes on when that master leaves, so that no agent stays without an answer.</summary>
    /// <param name="cancellationToken">Stops the wait, but not the search.</param>
    /// <returns>A task that ends when the result is published.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FindAsync(CancellationToken cancellationToken) => RefreshAsync(_stop.Token).WaitAsync(cancellationToken);

    /// <summary>Looks for agents and asks each for its models.</summary>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>A task that ends when the result is published.</returns>
    internal async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var agents = AgentLocator.Find(settings.Current, drivers);
            _agents = agents;
            foreach (var agent in agents)
            {
                _changes[agent.Id] = ReadChange(agent);
            }

            var known = _installations.Value;
            var results = new AgentInstallation[agents.Count];
            for (var index = 0; index < results.Length; index++)
            {
                var agent = agents[index];
                results[index] = Array.Find(known, item => item.Id == agent.Id && item.IsUsable && item.IsHosted == (agent.Cloud.Length > 0))
                    ?? Describe(agent, AgentInstallation.Checking);
            }

            Publish(results);

            // An agent can answer at once and publish the whole list, so the list is complete before the first question.
            var probes = new Task[results.Length];
            for (var index = 0; index < probes.Length; index++)
            {
                probes[index] = ProbeAsync(agents[index], results, index, cancellationToken);
            }

            await Task.WhenAll(probes).ConfigureAwait(false);
        }
        finally
        {
            _ = _refreshing.Release();
        }

        await FindUpdatesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asks again about what can change without AgentGrid: the usage of the accounts, agents that did not work, and agents that were installed, updated or removed.</summary>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>A task that ends when the result is published.</returns>
    internal async Task CheckAsync(CancellationToken cancellationToken)
    {
        await _refreshing.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!HasChanged(AgentLocator.Find(settings.Current, drivers)))
            {
                await CheckKnownAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
        }
        finally
        {
            _ = _refreshing.Release();
        }

        await RefreshAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Notes which MCP servers worked in a run.</summary>
    /// <param name="id">The agent.</param>
    /// <param name="servers">The servers.</param>
    internal void SetServers(string id, Dictionary<string, bool> servers)
    {
        if (servers.Count == 0)
        {
            return;
        }

        _servers[id] = servers;
        Publish(null);
    }

    /// <summary>Notes that an agent's account has no usage left.</summary>
    /// <param name="id">The agent.</param>
    /// <param name="state">Why.</param>
    /// <param name="resetsAt">When it has usage again, in Unix seconds, or zero when that is not known.</param>
    internal void SetLimited(string id, AccountState state, long resetsAt)
    {
        lock (_publishing)
        {
            _accounts.Set(id, state, resetsAt);
            Publish(null);
        }
    }

    /// <summary>Forgets that an account was used up, because its user topped it up.</summary>
    /// <param name="id">The agent.</param>
    internal void UseAgain(string id)
    {
        lock (_publishing)
        {
            if (_accounts.Forget(id))
            {
                Publish(null);
            }
        }
    }

    /// <summary>Publishes the agents whose accounts have usage again or get another try.</summary>
    internal void ReleaseLimits()
    {
        lock (_publishing)
        {
            if (_accounts.Release())
            {
                Publish(null);
            }
        }
    }

    /// <summary>Notes that agents get a newer version, so that they get no work and are not started, or that this is over.</summary>
    /// <param name="ids">The agents.</param>
    /// <param name="isUpdating">Whether they are being updated.</param>
    internal void SetUpdating(string[] ids, bool isUpdating)
    {
        lock (_publishing)
        {
            if (isUpdating)
            {
                _updating.UnionWith(ids);
            }
            else
            {
                _updating.ExceptWith(ids);
            }

            Publish(null);
        }
    }

    /// <summary>Checks whether an agent gets a newer version now.</summary>
    /// <param name="id">The agent.</param>
    /// <returns>Whether it does.</returns>
    internal bool IsUpdating(string id)
    {
        lock (_publishing)
        {
            return _updating.Contains(id);
        }
    }

    /// <summary>Finds an agent.</summary>
    /// <param name="id">The published identifier.</param>
    /// <param name="agent">How to launch it.</param>
    /// <param name="driver">How to speak to it.</param>
    /// <returns>Whether the agent is installed.</returns>
    internal bool TryFind(string id, [NotNullWhen(true)] out AgentSpec? agent, [NotNullWhen(true)] out IAgentDriver? driver)
    {
        foreach (var candidate in _agents)
        {
            if (candidate.Id != id)
            {
                continue;
            }

            agent = candidate;
            driver = FindDriver(candidate);
            return driver is not null;
        }

        agent = null;
        driver = null;
        return false;
    }

    /// <summary>Describes an agent that cannot be used.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="problem">The problem.</param>
    /// <returns>The description.</returns>
    private static AgentInstallation Describe(AgentSpec agent, string problem) =>
        new(agent.Id, agent.Kind, agent.Name, string.Empty, problem, [], default) { IsHosted = agent.Cloud.Length > 0 };

    /// <summary>Fills the gaps of a slow answer with what the agent said before.</summary>
    /// <param name="found">The models of the slow answer.</param>
    /// <param name="known">The models from before.</param>
    /// <returns>The models with all that is known about them.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ModelInfo[] KeepDetails(ModelInfo[] found, ModelInfo[] known) => Array.ConvertAll(
        found,
        model => model.DefaultEffort.Length == 0 && Array.Find(known, item => item.Id == model.Id && item.FullId == model.FullId) is { } old
            ? model with { DefaultEffort = old.DefaultEffort, HasUltracode = old.HasUltracode }
            : model);

    /// <summary>Reads when the program of an agent was last changed.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>The time, which is the same as long as the program is.</returns>
    private static DateTime ReadChange(AgentSpec agent)
    {
        try
        {
            return File.GetLastWriteTimeUtc(AgentLocator.Resolve(agent.Path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The owner may have saved an agent without a program. It is listed with its problem.
            return default;
        }
    }

    /// <summary>Checks whether agents were installed, updated or removed.</summary>
    /// <param name="agents">The agents that are there now.</param>
    /// <returns>Whether they are others than before.</returns>
    private bool HasChanged(List<AgentSpec> agents)
    {
        var known = _agents;
        if (agents.Count != known.Count || _installations.Value.Length != agents.Count)
        {
            return true;
        }

        for (var index = 0; index < agents.Count; index++)
        {
            if (agents[index].Id != known[index].Id || _changes.GetValueOrDefault(agents[index].Id) != ReadChange(agents[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Combines the servers in the agent's settings with what its last run showed.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>The servers that should work.</returns>
    private string[] MergeServers(AgentInstallation agent)
    {
        if (!_servers.TryGetValue(agent.Id, out var known))
        {
            return agent.Servers;
        }

        var names = new List<string>();
        foreach (var name in agent.Servers)
        {
            if (known.GetValueOrDefault(name, true))
            {
                names.Add(name);
            }
        }

        foreach (var (name, isAvailable) in known)
        {
            if (isAvailable && !names.Contains(name))
            {
                names.Add(name);
            }
        }

        return [.. names];
    }

    /// <summary>Remembers how much of the limits of an account is used.</summary>
    /// <param name="id">The agent.</param>
    /// <param name="usage">The limits, or null when the agent did not say them.</param>
    /// <returns>Whether that is news.</returns>
    private bool KeepUsage(string id, UsageWindow[]? usage)
    {
        if (usage is null || usage.AsSpan().SequenceEqual(_usage.GetValueOrDefault(id, [])))
        {
            return false;
        }

        _usage[id] = usage;
        return true;
    }

    /// <summary>Publishes the agents with the state of their accounts.</summary>
    /// <param name="found">The agents of a new search, or <see langword="null"/> to keep the last ones.</param>
    private void Publish(AgentInstallation[]? found)
    {
        lock (_publishing)
        {
            var agents = found ?? _installations.Value;
            var current = new AgentInstallation[agents.Length];
            for (var index = 0; index < current.Length; index++)
            {
                var agent = agents[index];
                var limit = _accounts.Get(agent.Id);
                var update = _updates.GetValueOrDefault(agent.Id, AgentUpdate.None);

                // Somebody may have installed the newer version since the last search.
                update = ReleaseVersion.IsNewer(update.Version, agent.Version) ? update : AgentUpdate.None;
                current[index] = agent with
                {
                    Problem = _updating.Contains(agent.Id) ? AgentInstallation.Updating : agent.Problem,
                    Account = limit.State,
                    LimitedUntil = limit.Until,
                    Usage = _usage.GetValueOrDefault(agent.Id, []),
                    Servers = MergeServers(agent),
                    NewVersion = update.Version,
                    UpdateCommand = update.Command,
                };
            }

            _installations.Value = current;
        }
    }

    /// <summary>Finds the driver of an agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>The driver, or <see langword="null"/> when the product is not supported.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private IAgentDriver? FindDriver(AgentSpec agent) => Array.Find(drivers, driver => driver.Kind == agent.Kind && driver.IsCloud == agent.Cloud.Length > 0);

    /// <summary>Asks the agents that work about their accounts and the others for everything.</summary>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>A task that ends when all agents have answered.</returns>
    private async Task CheckKnownAsync(CancellationToken cancellationToken)
    {
        var agents = _agents;
        AgentInstallation[] results = [.. _installations.Value];
        var checks = new Task[results.Length];
        for (var index = 0; index < checks.Length; index++)
        {
            checks[index] = results[index] is { IsUsable: true, IsPartial: false }
                ? CheckAccountAsync(agents[index], cancellationToken)
                : ProbeAsync(agents[index], results, index, cancellationToken);
        }

        await Task.WhenAll(checks).ConfigureAwait(false);
    }

    /// <summary>Asks one agent only whether its account has usage left.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>A task that ends when the answer is published.</returns>
    private async Task CheckAccountAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        if (FindDriver(agent) is not { } driver || IsUpdating(agent.Id))
        {
            return;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(patience ?? ProbeTimeout);
        try
        {
            var report = await driver.CheckAccountAsync(agent with { IsCatalogCheck = true }, deadline.Token).ConfigureAwait(false);
            lock (_publishing)
            {
                var hasNewUsage = KeepUsage(agent.Id, report.Usage);
                if (_accounts.Note(agent.Id, agent.Kind, report) || hasNewUsage)
                {
                    Publish(null);
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Nobody knows more than before. The next check asks again.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Looks for newer versions of the agents. That can take long, so the agents are published before.</summary>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>A task that ends when the result is published.</returns>
    private async Task FindUpdatesAsync(CancellationToken cancellationToken)
    {
        if (findUpdate is null)
        {
            return;
        }

        foreach (var agent in _agents)
        {
            if (agent.Cloud.Length > 0)
            {
                // Its maker updates it.
                continue;
            }

            var version = Array.Find(_installations.Value, item => item.Id == agent.Id)?.Version ?? string.Empty;
            var update = await findUpdate(agent, version, cancellationToken).ConfigureAwait(false);
            lock (_publishing)
            {
                if (_updates.GetValueOrDefault(agent.Id, AgentUpdate.None) == update)
                {
                    continue;
                }

                _updates[agent.Id] = update;
                Publish(null);
            }
        }
    }

    /// <summary>Asks one agent for its models and publishes the answer at once, so that a slow agent does not hold up the others.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="results">What is known about all agents.</param>
    /// <param name="index">The place of this agent.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>A task that ends when the answer is published.</returns>
    private async Task ProbeAsync(AgentSpec agent, AgentInstallation[] results, int index, CancellationToken cancellationToken)
    {
        // The other agents must be listed before the first answer is published.
        await Task.Yield();
        var result = await ProbeAsync(agent, cancellationToken).ConfigureAwait(false);
        for (var count = 1; result.Problem == NoAnswer && count < MaxProbes; count++)
        {
            result = await ProbeAsync(agent, cancellationToken).ConfigureAwait(false);
        }

        lock (_publishing)
        {
            var report = new AccountReport(result.Account, result.LimitedUntil == default ? 0 : result.LimitedUntil.ToUnixTimeSeconds());
            if (!_accounts.Note(agent.Id, agent.Kind, report) && !result.IsUsable && result.Problem == results[index].Problem)
            {
                // The agent still has the same problem, which is no news.
                return;
            }

            _ = KeepUsage(agent.Id, result.Usage.Length > 0 ? result.Usage : null);
            result = result with { IsHosted = agent.Cloud.Length > 0 };
            results[index] = result.IsPartial ? result with { Models = KeepDetails(result.Models, results[index].Models) } : result;
            Publish(results);
        }
    }

    /// <summary>Asks one agent for its models. A broken agent is listed with its problem and never hides the others.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>What the agent offers.</returns>
    private async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        if (FindDriver(agent) is not { } driver)
        {
            return Describe(agent, "AgentGrid does not support this agent.");
        }

        if (IsUpdating(agent.Id))
        {
            // Its files can only be replaced while it does not run.
            return Describe(agent, AgentInstallation.Updating);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(patience ?? ProbeTimeout);
        try
        {
            return await driver.ProbeAsync(agent with { IsCatalogCheck = true }, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Describe(agent, NoAnswer);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Describe(agent, exception.Message.Length > 0 ? exception.Message : "The agent cannot be used.");
        }
    }
}
