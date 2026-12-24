// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests.Fakes;

/// <summary>Runs several hosts and a master that has introduced them to each other.</summary>
internal sealed class TestGrid : IAsyncDisposable
{
    /// <summary>Gets the hosts.</summary>
    public List<TestNode> Nodes { get; } = [];

    /// <summary>Gets the master's connection to each host.</summary>
    public List<TestMaster> Masters { get; } = [];

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        foreach (var master in Masters)
        {
            await master.DisposeAsync().ConfigureAwait(false);
        }

        foreach (var node in Nodes)
        {
            await node.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Starts a grid.</summary>
    /// <param name="names">The names of the hosts.</param>
    /// <returns>The grid.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<TestGrid> StartAsync(params string[] names) => StartAsync([], names);

    /// <summary>Starts a grid whose last host has skills. The hosts know them from the start.</summary>
    /// <param name="skills">The skills of the last host.</param>
    /// <param name="names">The names of the hosts.</param>
    /// <returns>The grid.</returns>
    internal static async Task<TestGrid> StartAsync(SkillInfo[] skills, params string[] names)
    {
        var grid = new TestGrid();
        foreach (var name in names)
        {
            var node = new TestNode(name, name == names[^1] ? skills : []);
            grid.Nodes.Add(node);
            grid.Masters.Add(new(node.Endpoint));
        }

        foreach (var master in grid.Masters)
        {
            await master.ReadyAsync().ConfigureAwait(false);
        }

        grid.Introduce("127.0.0.1");
        return grid;
    }

    /// <summary>Tells every host where the others are.</summary>
    /// <param name="addresses">The addresses of each host.</param>
    internal void Introduce(params string[] addresses)
    {
        var hosts = Nodes.ConvertAll(node => new GridHost(node.Settings.Id, node.Settings.Name, addresses, node.Relay.Port, node.Endpoint.Fingerprint));
        for (var index = 0; index < hosts.Count; index++)
        {
            _ = Masters[index].Link.SetGrid(GridPlanner.CreateFor(hosts[index].HostId, hosts, "seed"));
        }
    }

    /// <summary>Describes the agent of a host.</summary>
    /// <param name="index">The host.</param>
    /// <returns>The node.</returns>
    internal NodeProfile Profile(int index)
    {
        var agent = Masters[index].Catalog[0];
        return new(Nodes[index].Settings.Id, agent.Id, agent.Name, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty);
    }

    /// <summary>Gives a task to the first host.</summary>
    /// <param name="prompt">What the user asks for.</param>
    /// <param name="orchestrators">The hosts that may lead.</param>
    /// <param name="workers">The hosts that may help.</param>
    /// <returns>The task.</returns>
    internal Guid Start(string prompt, int[] orchestrators, int[] workers)
    {
        var request = Create(prompt, orchestrators, workers);
        _ = Masters[orchestrators[0]].Link.StartTask(request);
        return request.TaskId;
    }

    /// <summary>Creates a task.</summary>
    /// <param name="prompt">What the user asks for.</param>
    /// <param name="orchestrators">The hosts that may lead.</param>
    /// <param name="workers">The hosts that may help.</param>
    /// <returns>The task.</returns>
    internal TaskRequest Create(string prompt, int[] orchestrators, int[] workers) => new(
        Guid.NewGuid(),
        prompt,
        Array.ConvertAll(orchestrators, Profile),
        Array.ConvertAll(workers, Profile),
        string.Empty,
        string.Empty);
}
