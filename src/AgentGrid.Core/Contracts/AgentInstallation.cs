// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes an agent installed on a node.</summary>
/// <param name="Id">The identifier that stays the same across node restarts.</param>
/// <param name="Kind">The agent product.</param>
/// <param name="Name">The display name.</param>
/// <param name="Version">The installed version.</param>
/// <param name="Problem">Why the agent cannot be used, or an empty string.</param>
/// <param name="Models">The models the agent offers.</param>
/// <param name="LimitedUntil">When the account has usage left again or gets another try, or the default value when it is not used up.</param>
internal sealed record AgentInstallation(
    string Id,
    AgentKind Kind,
    string Name,
    string Version,
    string Problem,
    ModelInfo[] Models,
    DateTimeOffset LimitedUntil)
{
    /// <summary>The problem of an agent that has not answered yet.</summary>
    public const string Checking = "AgentGrid is asking the agent for its models";

    /// <summary>The problem of an agent that gets a newer version.</summary>
    public const string Updating = "The agent is being updated";

    /// <summary>Gets whether the account has usage left.</summary>
    public AccountState Account { get; init; }

    /// <summary>Gets the provider commands that can also include built-in actions.</summary>
    public SkillInfo[] Commands { get; init; } = [];

    /// <summary>Gets the skills that are installed for the agent.</summary>
    public SkillInfo[] Skills { get; init; } = [];

    /// <summary>Gets the names of the MCP servers the agent can use.</summary>
    public string[] Servers { get; init; } = [];

    /// <summary>Gets how much of the limits of the account is used, or an empty list when nobody knows.</summary>
    public UsageWindow[] Usage { get; init; } = [];

    /// <summary>Gets a newer version of the agent, or an empty string when there is none or nobody knows.</summary>
    public string NewVersion { get; init; } = string.Empty;

    /// <summary>Gets the command that brings the agent to that version, or an empty string when AgentGrid does not know it.</summary>
    public string UpdateCommand { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the agent was too slow to say everything about its models. Only its host knows this, and asks again soon.</summary>
    public bool IsPartial { get; init; }

    /// <summary>Gets whether the provider runs in a hosted job outside the local worktree.</summary>
    public bool IsHosted { get; init; }

    /// <summary>Gets a value indicating whether the agent can take work.</summary>
    public bool IsUsable => Problem.Length == 0;

    /// <summary>Checks whether the agent can take work now.</summary>
    /// <param name="now">The current time.</param>
    /// <returns>Whether it can.</returns>
    internal bool IsAvailable(DateTimeOffset now) => IsUsable && LimitedUntil <= now;

    /// <summary>Checks whether the agent has a skill or an MCP server, under this name or another one of its family.</summary>
    /// <param name="tool">The name of the skill or server.</param>
    /// <returns>Whether it has one.</returns>
    internal bool Has(string tool) =>
        Array.Exists(Skills, skill => ToolFamily.IsSame(skill.Name, tool)) || Array.Exists(Servers, server => ToolFamily.IsSame(server, tool));
}
