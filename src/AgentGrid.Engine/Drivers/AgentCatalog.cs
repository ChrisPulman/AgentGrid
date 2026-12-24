// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Engine.Drivers;

/// <summary>Knows the agents installed on this node and publishes what they offer.</summary>
/// <param name="settings">The owner's settings.</param>
/// <param name="drivers">The supported products.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class AgentCatalog(OwnerSettings settings, IAgentDriver[] drivers, TimeProvider timeProvider) : IDisposable
{
    /// <summary>How often a slow agent is asked. Its first start after a restart of the host can take long.</summary>
    private const int MaxProbes = 3;

    /// <summary>The problem of an agent that is too slow.</summary>
    private const string NoAnswer = "The agent did not answer in time.";

    /// <summary>How long an agent may take to answer. The first start after an update can be slow.</summary>
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(45);

    /// <summary>How long to leave an account alone when it did not say when it has usage left again.</summary>
    private static readonly TimeSpan UnknownReset = TimeSpan.FromMinutes(15);

    /// <summary>Allows one refresh at a time.</summary>
    private readonly SemaphoreSlim _refreshing = new(1, 1);

    /// <summary>Guards the published list.</summary>
    private readonly Lock _publishing = new();

    /// <summary>The accounts that are used up, and until when.</summary>
    private readonly ConcurrentDictionary<string, DateTimeOffset> _limited = [];

    /// <summary>Which MCP servers worked in the last run of each agent.</summary>
    private readonly ConcurrentDictionary<string, Dictionary<string, bool>> _servers = [];

    /// <summary>What the agents offer.</summary>
    private readonly StateSignal<AgentInstallation[]> _installations = new([]);

    /// <summary>How to launch the agents.</summary>
    private volatile IReadOnlyList<AgentSpec> _agents = [];

    /// <summary>Gets what the agents offer.</summary>
    public IObservable<AgentInstallation[]> Installations => _installations;

    /// <inheritdoc/>
    public void Dispose()
    {
        _installations.Dispose();
        _refreshing.Dispose();
    }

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
            var known = _installations.Value;
            var results = new AgentInstallation[agents.Count];
            for (var index = 0; index < results.Length; index++)
            {
                var agent = agents[index];
                results[index] = Array.Find(known, item => item.Id == agent.Id && item.IsUsable) ?? Describe(agent, AgentInstallation.Checking);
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
    /// <param name="resetsAt">When it has usage again, in Unix seconds, or zero when that is not known.</param>
    internal void SetLimited(string id, long resetsAt)
    {
        var now = timeProvider.GetUtcNow();
        var until = resetsAt > now.ToUnixTimeSeconds() ? DateTimeOffset.FromUnixTimeSeconds(resetsAt) : now + UnknownReset;
        _limited[id] = until;
        Publish(null);
    }

    /// <summary>Publishes the agents whose accounts have usage again.</summary>
    internal void ReleaseLimits()
    {
        var now = timeProvider.GetUtcNow();
        var hasChanged = false;
        foreach (var (id, until) in _limited)
        {
            hasChanged |= until <= now && _limited.TryRemove(id, out _);
        }

        if (hasChanged)
        {
            Publish(null);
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
            driver = FindDriver(candidate.Kind);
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
    private static AgentInstallation Describe(AgentSpec agent, string problem) => new(agent.Id, agent.Kind, agent.Name, string.Empty, problem, [], default);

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

    /// <summary>Publishes the agents with the state of their accounts.</summary>
    /// <param name="found">The agents of a new search, or <see langword="null"/> to keep the last ones.</param>
    private void Publish(AgentInstallation[]? found)
    {
        lock (_publishing)
        {
            foreach (var item in found ?? [])
            {
                if (item.LimitedUntil != default)
                {
                    _limited[item.Id] = item.LimitedUntil;
                }
            }

            var agents = found ?? _installations.Value;
            var current = new AgentInstallation[agents.Length];
            for (var index = 0; index < current.Length; index++)
            {
                var agent = agents[index];
                current[index] = agent with { LimitedUntil = _limited.GetValueOrDefault(agent.Id), Servers = MergeServers(agent) };
            }

            _installations.Value = current;
        }
    }

    /// <summary>Finds the driver of a product.</summary>
    /// <param name="kind">The product.</param>
    /// <returns>The driver, or <see langword="null"/> when the product is not supported.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private IAgentDriver? FindDriver(AgentKind kind) => Array.Find(drivers, driver => driver.Kind == kind);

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
            results[index] = result;
            Publish(results);
        }
    }

    /// <summary>Asks one agent for its models. A broken agent is listed with its problem and never hides the others.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="cancellationToken">Stops the attempt.</param>
    /// <returns>What the agent offers.</returns>
    private async Task<AgentInstallation> ProbeAsync(AgentSpec agent, CancellationToken cancellationToken)
    {
        if (FindDriver(agent.Kind) is not { } driver)
        {
            return Describe(agent, "AgentGrid does not support this agent.");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(ProbeTimeout);
        try
        {
            return await driver.ProbeAsync(agent, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Describe(agent, NoAnswer);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            return Describe(agent, exception.Message);
        }
    }
}
