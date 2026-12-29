// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Settings;

/// <summary>Describes an agent the node's owner added by hand, such as a second account.</summary>
internal sealed record LocalAgent
{
    /// <summary>Gets a value indicating whether this is a managed local account profile.</summary>
    public bool IsAccountProfile { get; init; }

    /// <summary>Gets the agent product.</summary>
    public AgentKind Kind { get; init; }

    /// <summary>Gets the display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the executable.</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>Gets the arguments that make the program serve the Agent Client Protocol. They are empty for a product that AgentGrid knows.</summary>
    public string[] Arguments { get; init; } = [];

    /// <summary>Gets the environment in the cloud of the maker where the agent works, or an empty string when it works on this machine.</summary>
    public string Cloud { get; init; } = string.Empty;

    /// <summary>Gets the environment variables set for this agent only.</summary>
    public Dictionary<string, string> Environment { get; init; } = [];
}
