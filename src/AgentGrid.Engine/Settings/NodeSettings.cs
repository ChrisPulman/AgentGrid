// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text.Json.Serialization;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;

namespace AgentGrid.Engine.Settings;

/// <summary>Holds the settings that belong to the node's owner. No master can change them.</summary>
internal sealed record NodeSettings
{
    /// <summary>The address that accepts connections from this machine only.</summary>
    public const string LoopbackAddress = "127.0.0.1";

    /// <summary>The address that accepts connections from every network.</summary>
    public const string AnyAddress = "0.0.0.0";

    /// <summary>Gets the node's display name.</summary>
    public string Name { get; init; } = Environment.MachineName;

    /// <summary>Gets the identifier that never changes.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>Gets the address to listen on. Use 0.0.0.0 to accept masters on other machines.</summary>
    public string Address { get; init; } = LoopbackAddress;

    /// <summary>Gets a value indicating whether other machines may connect.</summary>
    [JsonIgnore]
    public bool IsShared => !IPAddress.TryParse(Address, out var address) || !IPAddress.IsLoopback(address);

    /// <summary>Gets the port to listen on.</summary>
    public int Port { get; init; } = ProtocolLimits.DefaultPort;

    /// <summary>Gets the folder used when a run names none.</summary>
    public string DefaultFolder { get; init; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Gets the limits that no master can exceed.</summary>
    public NodeLimits Limits { get; init; } = DefaultLimits.Create(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

    /// <summary>Gets the agents added by hand.</summary>
    public LocalAgent[] Agents { get; init; } = [];

    /// <summary>Gets the identifiers of agents that were found but must not be used.</summary>
    public string[] DisabledAgents { get; init; } = [];

    /// <summary>Gets when this computer must not go to sleep.</summary>
    public AwakeMode Awake { get; init; }

    /// <summary>Gets a value indicating whether masters may install agents that are missing here. They can only choose from a fixed list.</summary>
    public bool AllowsInstalls { get; init; } = true;

    /// <summary>Gets a value indicating whether only the private network of Tailscale and this machine may connect.</summary>
    public bool IsPrivate { get; init; }

    /// <summary>Gets a value indicating whether masters may bring newer versions of AgentGrid to this computer.</summary>
    public UpdateChoice Updates { get; init; }

    /// <summary>Gets the session of an agent in whose cloud environment the node runs, or an empty string.</summary>
    public string Cloud { get; init; } = string.Empty;

    /// <summary>Gets how patient an orchestrator on this host is.</summary>
    public OrchestratorOptions Orchestrator { get; init; } = new();
}
