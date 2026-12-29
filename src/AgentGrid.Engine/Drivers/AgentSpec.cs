// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Credentials;

namespace AgentGrid.Engine.Drivers;

/// <summary>Holds what the node needs to launch an installed agent. It never leaves the node.</summary>
/// <param name="Id">The published identifier.</param>
/// <param name="Kind">The agent product.</param>
/// <param name="Name">The display name.</param>
/// <param name="Path">The executable.</param>
/// <param name="Environment">Extra environment variables from the owner's settings.</param>
internal sealed record AgentSpec(
    string Id,
    AgentKind Kind,
    string Name,
    string Path,
    IReadOnlyDictionary<string, string> Environment)
{
    /// <summary>Gets a value indicating whether this is a managed local account profile.</summary>
    public bool IsAccountProfile { get; init; }

    /// <summary>Gets the arguments from the owner's settings. When there are none, the driver uses its own.</summary>
    public string[] Arguments { get; init; } = [];

    /// <summary>Gets the environment in the cloud of the maker where the agent works, or an empty string when it works on this machine.</summary>
    public string Cloud { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the catalog is probing capabilities or account status without a task.</summary>
    internal bool IsCatalogCheck { get; init; }

    /// <summary>Gets the task host identity for local Git commands, or null to block publication.</summary>
    internal Projects.GitAccount? PublicationAccount { get; init; }

    /// <summary>Gets the resolved credential shield for this invocation.</summary>
    internal SecretShield? Shield { get; init; }
}
