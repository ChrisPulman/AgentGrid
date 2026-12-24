// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Collects the answers of Codex to the questions of a probe.</summary>
internal sealed class CodexProbe
{
    /// <summary>The questions and the numbers of their requests.</summary>
    internal static readonly ImmutableArray<(int Id, string Method)> Questions =
    [
        (AccountId, "account/read"),
        (LimitsId, "account/rateLimits/read"),
        (ModelsId, "model/list"),
        (SkillsId, "skills/list"),
        (SettingsId, "config/read"),
    ];

    /// <summary>The number of the question for the account.</summary>
    private const int AccountId = 4;

    /// <summary>The number of the question for the usage limits.</summary>
    private const int LimitsId = 5;

    /// <summary>The number of the question for the models.</summary>
    private const int ModelsId = 6;

    /// <summary>The number of the question for the skills.</summary>
    private const int SkillsId = 7;

    /// <summary>The number of the question for the settings.</summary>
    private const int SettingsId = 8;

    /// <summary>The usage limits.</summary>
    private readonly LimitWatch _limit = new();

    /// <summary>The questions without an answer.</summary>
    private int _open = Questions.Length;

    /// <summary>Why the agent cannot be used.</summary>
    private string _problem = string.Empty;

    /// <summary>The models.</summary>
    private ModelInfo[] _models = [];

    /// <summary>The skills.</summary>
    private SkillInfo[] _skills = [];

    /// <summary>The names of the MCP servers.</summary>
    private string[] _servers = [];

    /// <summary>Adds a line of output.</summary>
    /// <param name="root">The line.</param>
    /// <returns>Whether all questions are answered. An older agent answers some with an error, which is fine.</returns>
    internal bool Add(JsonCursor root)
    {
        var id = root[JsonNames.Id].GetInt64();
        if (id is < AccountId or > SettingsId)
        {
            return false;
        }

        _open--;
        Read(id, root[JsonNames.Result]);
        return _open == 0;
    }

    /// <summary>Describes the agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="version">The version.</param>
    /// <returns>The description.</returns>
    internal AgentInstallation Describe(AgentSpec agent, string version) =>
        new(agent.Id, agent.Kind, agent.Name, version, _problem, _models, _limit.LimitedUntil) { Account = _limit.State, Skills = _skills, Servers = _servers };

    /// <summary>Reads the models.</summary>
    /// <param name="list">A cursor on the list.</param>
    /// <returns>The models.</returns>
    private static ModelInfo[] ReadModels(JsonCursor list)
    {
        var models = new List<ModelInfo>();
        while (list.MoveNext(out var model))
        {
            if (model["hidden"u8].Token == JsonTokenType.True)
            {
                continue;
            }

            models.Add(new(
                model[JsonNames.Id].GetString(),
                model["displayName"u8].GetString(),
                model["description"u8].GetString(),
                model["isDefault"u8].Token == JsonTokenType.True,
                JsonLists.ReadStrings(model["supportedReasoningEfforts"u8], "reasoningEffort"u8)));
        }

        return [.. models];
    }

    /// <summary>Reads an answer.</summary>
    /// <param name="id">The question.</param>
    /// <param name="result">The answer.</param>
    private void Read(long id, JsonCursor result)
    {
        switch (id)
        {
            case AccountId when result["requiresOpenaiAuth"u8].Token == JsonTokenType.True && !result["account"u8].Exists:
                {
                    _problem = "Sign in to Codex on this node first. Open a terminal there and run: codex login";
                    break;
                }

            case LimitsId:
                {
                    // An account that is not a subscription has no limits to read. That is fine.
                    _limit.ReadCodex(result["rateLimits"u8]);
                    _limit.ReadCodexPermission(result["ordinaryUsageAllowed"u8]);
                    break;
                }

            case ModelsId:
                {
                    _models = ReadModels(result["data"u8]);
                    break;
                }

            case SkillsId:
                {
                    var folders = result["data"u8];
                    _skills = folders.MoveNext(out var folder) ? ToolLists.ReadSkills(folder["skills"u8]) : [];
                    break;
                }

            case SettingsId:
                {
                    _servers = ToolLists.ReadServers(result["config"u8]["mcp_servers"u8]);
                    break;
                }
        }
    }
}
