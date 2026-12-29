// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.Core;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Hosting;

namespace AgentGrid.Node;

/// <summary>Shows what the node on this machine reports.</summary>
internal static class StatusCommand
{
    /// <summary>The bytes in a gibibyte.</summary>
    private const double Gibibyte = 1024 * 1024 * 1024;

    /// <summary>How long to wait for the node's first reports.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(50);

    /// <summary>Shows the status.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> RunAsync(TextWriter output)
    {
        using var deadline = new CancellationTokenSource(Patience);
        await using var link = await NodeConnector.ConnectAsync(NodeHost.ReadEndpoint(AgentGridPaths.Node), Guid.Empty, deadline.Token).ConfigureAwait(false);
        var node = link.Acceptance.Node;
        await output.WriteLineAsync($"{node.Name} ({node.Platform}), AgentGrid {node.Version}").ConfigureAwait(false);
        var hasStatus = false;
        var hasCatalog = false;
        while (!(hasStatus && hasCatalog) && await link.Reader.ReadAsync(deadline.Token).ConfigureAwait(false))
        {
            var text = Describe(link.Reader, node.Platform);
            if (text.Length == 0)
            {
                continue;
            }

            hasCatalog |= link.Reader.Kind == MessageKind.Catalog;
            var isNew = link.Reader.Kind != MessageKind.Status || !hasStatus;
            hasStatus |= link.Reader.Kind == MessageKind.Status;
            if (isNew)
            {
                await output.WriteLineAsync(text).ConfigureAwait(false);
            }
        }

        return 0;
    }

    /// <summary>Describes a message.</summary>
    /// <param name="reader">The reader.</param>
    /// <param name="platform">Reported host platform.</param>
    /// <returns>The description, or an empty string when the message says nothing yet.</returns>
    private static string Describe(FrameReader reader, string platform) => reader.Kind switch
    {
        MessageKind.Status => DescribeStatus(reader),
        MessageKind.Catalog => DescribeCatalog(reader, platform),
        _ => string.Empty,
    };

    /// <summary>Describes the load.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>The description.</returns>
    private static string DescribeStatus(FrameReader reader)
    {
        var status = WireCodec.ReadStatus(reader.Payload);
        if (status.TotalMemory == 0)
        {
            return string.Empty;
        }

        var available = (status.AvailableMemory / Gibibyte).ToString("0.0", CultureInfo.InvariantCulture);
        var total = (status.TotalMemory / Gibibyte).ToString("0.0", CultureInfo.InvariantCulture);
        return $"""
            Load: CPU {(int)status.CpuPercent}%, {available} of {total} GiB free ({status.Pressure})
            Agents: {status.Running} of {status.Capacity} running, {status.Queued} waiting
            """;
    }

    /// <summary>Describes the installed agents.</summary>
    /// <param name="reader">The reader.</param>
    /// <param name="platform">Reported host platform.</param>
    /// <returns>The description.</returns>
    private static string DescribeCatalog(FrameReader reader, string platform)
    {
        var lines = new List<string>();
        foreach (var agent in WireCodec.ReadCatalog(reader.Payload))
        {
            var system = ExecutionPlatform.Resolve(platform, agent);
            var location = agent.IsHosted ? $"Cloud · {system} (default)" : system;
            lines.Add(agent.IsUsable
                ? $"[{location}] {agent.Name} {agent.Version}{DescribeAccount(agent)}: {string.Join(", ", Array.ConvertAll(agent.Models, static model => model.Id))}"
                : $"[{location}] {agent.Name} {agent.Version}: {agent.Problem}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Describes an account that is used up.</summary>
    /// <param name="agent">The agent.</param>
    /// <returns>The description, or an empty string when the account has usage left.</returns>
    private static string DescribeAccount(AgentInstallation agent) => agent.Account switch
    {
        AccountState.NoCredits => " (out of credits)",
        AccountState.UsedUp or AccountState.UsedUpForNow => $" (no usage left until {agent.LimitedUntil.ToLocalTime():g})",
        _ => string.Empty,
    };
}
