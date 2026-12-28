// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Asks Codex about its account, models and tools.</summary>
/// <param name="process">The agent.</param>
/// <param name="folder">The folder whose settings count as well, or an empty string for the owner's settings alone.</param>
internal sealed class CodexProbe(AgentProcess process, string folder = "")
{
    /// <summary>The questions about the models and the numbers of their requests.</summary>
    internal static readonly ImmutableArray<(int Id, string Method)> ModelQuestions = [(ModelsId, ModelList), (SettingsId, "config/read")];

    /// <summary>The question about the usage and the number of its request.</summary>
    internal static readonly ImmutableArray<(int Id, string Method)> AccountQuestions = [(LimitsId, "account/rateLimits/read")];

    /// <summary>Resolves skills in the active folder.</summary>
    internal static readonly ImmutableArray<(int Id, string Method)> SkillQuestions = [(SkillsId, "skills/list")];

    /// <summary>All questions and the numbers of their requests.</summary>
    internal static readonly ImmutableArray<(int Id, string Method)> AllQuestions =
        [(AccountId, "account/read"), .. AccountQuestions, (SkillsId, "skills/list"), .. ModelQuestions];

    /// <summary>The question for the models.</summary>
    private const string ModelList = "model/list";

    /// <summary>How many parts of the list of models are read. More are a mistake of the agent.</summary>
    private const int MaxPages = 50;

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

    /// <summary>The models, also those that are not shown.</summary>
    private readonly List<(ModelInfo Model, bool IsHidden)> _models = [];

    /// <summary>Where the list of models goes on, or an empty string at its end.</summary>
    private string _nextPage = string.Empty;

    /// <summary>The parts of the list of models that were read.</summary>
    private int _pages;

    /// <summary>The model in the owner's settings, or an empty string.</summary>
    private string _ownModel = string.Empty;

    /// <summary>The effort in the owner's settings, or an empty string.</summary>
    private string _ownEffort = string.Empty;

    /// <summary>Why the agent cannot be used.</summary>
    private string _problem = string.Empty;

    /// <summary>The skills.</summary>
    private SkillInfo[] _skills = [];

    /// <summary>The names of the MCP servers.</summary>
    private string[] _servers = [];

    /// <summary>How much of the limits is used, or null when Codex did not say it.</summary>
    private UsageWindow[]? _usage;

    /// <summary>Gets the state of the account.</summary>
    public AccountReport Account => new(_limit.State, _limit.LimitedUntil == default ? 0 : _limit.LimitedUntil.ToUnixTimeSeconds()) { Usage = _usage };

    /// <summary>Gets all configured MCP names, including disabled entries.</summary>
    internal List<string> ConfiguredServers { get; } = [];

    /// <summary>Gets whether the owner has already configured the reserved memory server name.</summary>
    internal bool MemoryNameInUse { get; private set; }

    /// <summary>Gets or sets the name of the skill to resolve for the current turn.</summary>
    internal string RequestedSkill { get; init; } = string.Empty;

    /// <summary>Gets the unique enabled path returned by the provider on this node.</summary>
    internal string SkillPath { get; private set; } = string.Empty;

    /// <summary>Sends questions and collects the answers. An older agent answers some with an error, which is fine.</summary>
    /// <param name="questions">The questions.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns><see langword="false"/> when the agent stopped before the last answer.</returns>
    internal async Task<bool> AskAsync(ImmutableArray<(int Id, string Method)> questions, CancellationToken cancellationToken)
    {
        foreach (var question in questions)
        {
            await SendAsync(question.Id, question.Method, string.Empty, cancellationToken).ConfigureAwait(false);
        }

        for (var open = questions.Length; open > 0;)
        {
            if (!await process.ReadMessageAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            if (!Read())
            {
                continue;
            }

            if (_nextPage.Length > 0 && _pages < MaxPages)
            {
                await SendAsync(ModelsId, ModelList, _nextPage, cancellationToken).ConfigureAwait(false);
                _nextPage = string.Empty;
                continue;
            }

            open--;
        }

        return true;
    }

    /// <summary>Describes the agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="version">The version.</param>
    /// <returns>The description.</returns>
    internal AgentInstallation Describe(AgentSpec agent, string version) =>
        new(agent.Id, agent.Kind, agent.Name, version, _problem, ListModels(), _limit.LimitedUntil)
        {
            Account = _limit.State,
            Usage = _usage ?? [],
            Skills = _skills,
            Servers = _servers,
            Commands = [new(CodexCompaction.Name, "Summarise this Codex session to free context space")],
        };

    /// <summary>Finds the model and the effort that Codex uses by itself. A model from the settings of the owner need not be in the list.</summary>
    /// <param name="id">The model of the run, or an empty string for Codex's own.</param>
    /// <returns>The model and its effort. Each one is an empty string when nobody knows it.</returns>
    internal (string Model, string Effort) Settle(string id) => Array.Find(ListModels(), model => id.Length > 0 ? model.Id == id : model.IsDefault) is { } known
        ? (known.Id, known.DefaultEffort)
        : (id.Length > 0 ? id : _ownModel, _ownEffort);

    /// <summary>Reads a model.</summary>
    /// <param name="model">A cursor on the model.</param>
    /// <returns>What Codex says about it.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ModelInfo ReadModel(JsonCursor model) => new(
        model[JsonNames.Id].GetString(),
        model["displayName"u8].GetString(),
        model["description"u8].GetString(),
        model["isDefault"u8].Token == JsonTokenType.True,
        JsonLists.ReadStrings(model["supportedReasoningEfforts"u8], "reasoningEffort"u8)) { DefaultEffort = model["defaultReasoningEffort"u8].GetString() };

    /// <summary>Writes a question.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="question">The question, where a list goes on, and the folder whose settings count.</param>
    private static void Write(Utf8JsonWriter writer, (int Id, string Method, string Page, string Folder) question)
    {
        writer.WriteNumber(JsonNames.Id, question.Id);
        writer.WriteString(JsonNames.Method, question.Method);
        writer.WriteStartObject(JsonNames.Params);
        if (question.Page.Length > 0)
        {
            writer.WriteString("cursor", question.Page);
        }

        if (question.Id == ModelsId)
        {
            // Codex leaves out hidden models by itself, but the owner can use one.
            writer.WriteBoolean("includeHidden", true);
        }

        if (question.Id == SkillsId && question.Folder.Length > 0)
        {
            writer.WriteStartArray("cwds");
            writer.WriteStringValue(question.Folder);
            writer.WriteEndArray();
        }

        if (question.Id == SettingsId && question.Folder.Length > 0)
        {
            writer.WriteString("cwd", question.Folder);
        }

        writer.WriteEndObject();
    }

    /// <summary>Sends a question.</summary>
    /// <param name="id">The number of the question.</param>
    /// <param name="method">The question.</param>
    /// <param name="page">Where a list goes on, or an empty string for its beginning.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the question is sent.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Task SendAsync(int id, string method, string page, CancellationToken cancellationToken) => process.WriteAsync((id, method, page, folder), Write, cancellationToken);

    /// <summary>Lists the models with what the owner's settings say about them.</summary>
    /// <returns>The models that can be chosen.</returns>
    private ModelInfo[] ListModels()
    {
        var models = new List<ModelInfo>(_models.Count);
        foreach (var (model, isHidden) in _models)
        {
            var isOwn = model.Id == _ownModel;
            if (isHidden && !isOwn)
            {
                continue;
            }

            models.Add(model with
            {
                IsDefault = isOwn || (_ownModel.Length == 0 && model.IsDefault),
                DefaultEffort = model.Efforts.Contains(_ownEffort) ? _ownEffort : model.DefaultEffort,
            });
        }

        return [.. models];
    }

    /// <summary>Resolves command names only against the provider's own enabled skills.</summary>
    /// <param name="skills">The workspace listing.</param>
    private void ReadSkills(JsonCursor skills)
    {
        _skills = ToolLists.ReadSkills(skills);
        if (RequestedSkill.Length == 0)
        {
            return;
        }

        while (skills.MoveNext(out var item))
        {
            if (item["enabled"u8].Token == JsonTokenType.False || item["name"u8].GetString() != RequestedSkill)
            {
                continue;
            }

            if (SkillPath.Length > 0)
            {
                SkillPath = string.Empty;
                return;
            }

            SkillPath = item["path"u8].GetString();
        }
    }

    /// <summary>Reads the current line.</summary>
    /// <returns>Whether it answers a question.</returns>
    private bool Read()
    {
        var root = new JsonCursor(process.Line.Span);
        var id = root[JsonNames.Id].GetInt64();
        if (root[JsonNames.Method].Exists || id is < AccountId or > SettingsId)
        {
            return false;
        }

        Read(id, root[JsonNames.Result]);
        return true;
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
                    _usage = UsageReader.ReadCodex(result["rateLimits"u8]);
                    _limit.ReadCodexPermission(result["ordinaryUsageAllowed"u8]);
                    break;
                }

            case ModelsId:
                {
                    ReadModels(result["data"u8]);
                    (_nextPage, _pages) = (result["nextCursor"u8].GetString(), _pages + 1);
                    break;
                }

            case SkillsId:
                {
                    var folders = result["data"u8];
                    if (folders.MoveNext(out var folder))
                    {
                        ReadSkills(folder["skills"u8]);
                    }

                    break;
                }

            case SettingsId:
                {
                    var config = result["config"u8];
                    var configured = config["mcp_servers"u8];
                    MemoryNameInUse = configured["agentgrid_memory"u8].Exists;
                    while (configured.MoveNext(out var name, out _))
                    {
                        ConfiguredServers.Add(name);
                    }

                    (_ownModel, _ownEffort) = (config["model"u8].GetString(), config["model_reasoning_effort"u8].GetString());
                    _servers = ToolLists.ReadServers(config["mcp_servers"u8]);
                    break;
                }
        }
    }

    /// <summary>Reads a part of the models.</summary>
    /// <param name="list">A cursor on the list.</param>
    private void ReadModels(JsonCursor list)
    {
        while (list.MoveNext(out var item))
        {
            var model = ReadModel(item);
            if (!_models.Exists(known => known.Model.Id == model.Id))
            {
                _models.Add((model, item["hidden"u8].Token == JsonTokenType.True));
            }
        }
    }
}
