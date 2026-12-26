// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Collects what Copilot's server says about itself.</summary>
internal sealed class CopilotAnswers
{
    /// <summary>The number of the question for the version.</summary>
    private const int VersionId = 1;

    /// <summary>The number of the question for the usage.</summary>
    private const int QuotaId = 2;

    /// <summary>The number of the question for the plan.</summary>
    private const int PlanId = 3;

    /// <summary>The number of the question for the models.</summary>
    private const int ModelsId = 4;

    /// <summary>The number of the question for the skills.</summary>
    private const int SkillsId = 5;

    /// <summary>The credits or premium requests.</summary>
    private CopilotQuota _credits;

    /// <summary>The conversations.</summary>
    private CopilotQuota _chat;

    /// <summary>The name of the plan.</summary>
    private string _plan = string.Empty;

    /// <summary>The version of Copilot.</summary>
    private string _version = string.Empty;

    /// <summary>The models that can be used.</summary>
    private ModelInfo[] _models = [];

    /// <summary>The skills.</summary>
    private SkillInfo[] _skills = [];

    /// <summary>Gets the questions about the account and their numbers.</summary>
    public static ImmutableArray<(int Id, string Method)> AccountQuestions { get; } = [(QuotaId, "account.getQuota"), (PlanId, "account.getCurrentAuth")];

    /// <summary>Gets all questions and their numbers.</summary>
    public static ImmutableArray<(int Id, string Method)> AllQuestions { get; } =
        [(VersionId, "connect"), .. AccountQuestions, (ModelsId, "models.list"), (SkillsId, "skills.discover")];

    /// <summary>Gets a value indicating whether Copilot has listed its models.</summary>
    public bool HasModels => _models.Length > 0;

    /// <summary>Gets a value indicating whether the credits at GitHub say something about the agent. They do not when its owner pays another provider.</summary>
    public bool UsesCredits { get; init; } = true;

    /// <summary>Gets the state of the account.</summary>
    public AccountReport Account => UsesCredits ? CopilotQuota.Judge(_credits, _chat, _plan) : default;

    /// <summary>Adds an answer. One that is an error adds nothing.</summary>
    /// <param name="id">The question.</param>
    /// <param name="result">The answer.</param>
    internal void Add(long id, JsonCursor result)
    {
        switch (id)
        {
            case VersionId:
                {
                    _version = result["version"u8].GetString();
                    break;
                }

            case QuotaId:
                {
                    var quotas = result["quotaSnapshots"u8];
                    (_credits, _chat) = (CopilotQuota.Read(quotas["premium_interactions"u8]), CopilotQuota.Read(quotas["chat"u8]));
                    break;
                }

            case PlanId:
                {
                    // The answer also holds the user's name, which nobody needs here.
                    _plan = result["authInfo"u8]["copilotUser"u8]["copilot_plan"u8].GetString();
                    break;
                }

            case ModelsId:
                {
                    _models = ReadModels(result["models"u8]);
                    break;
                }

            case SkillsId:
                {
                    _skills = ToolLists.ReadSkills(result["skills"u8]);
                    break;
                }
        }
    }

    /// <summary>Describes the agent.</summary>
    /// <param name="agent">The agent.</param>
    /// <param name="ownModel">The model in the owner's settings, or an empty string.</param>
    /// <returns>The description.</returns>
    internal AgentInstallation Describe(AgentSpec agent, string ownModel)
    {
        var account = Account;
        var models = Array.ConvertAll(_models, model => model.Id == ownModel ? model with { IsDefault = true } : model);
        return new(agent.Id, agent.Kind, agent.Name, _version, string.Empty, models, account.LimitedUntil) { Account = account.State, Usage = account.Usage ?? [], Skills = _skills };
    }

    /// <summary>Reads the models that the account can use.</summary>
    /// <param name="list">The list.</param>
    /// <returns>The models.</returns>
    private static ModelInfo[] ReadModels(JsonCursor list)
    {
        var models = new List<ModelInfo>();
        while (list.MoveNext(out var model))
        {
            // A model that needs a consent on GitHub first would only fail.
            var policy = model["policy"u8]["state"u8];
            var id = model[JsonNames.Id].GetString();
            if ((policy.Exists && !policy.Is("enabled"u8)) || models.Exists(item => item.Id == id))
            {
                continue;
            }

            var name = model["name"u8].GetString();
            models.Add(new(id, name.Length > 0 ? name : id, DescribeModel(model), IsDefault: false, JsonLists.ReadStrings(model["supportedReasoningEfforts"u8]))
            {
                DefaultEffort = model["defaultReasoningEffort"u8].GetString(),
            });
        }

        return [.. models];
    }

    /// <summary>Describes what a model is good for and what it costs.</summary>
    /// <param name="model">The model.</param>
    /// <returns>The description.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string DescribeModel(JsonCursor model)
    {
        var text = new StringBuilder(model["modelPickerCategory"u8].GetString());
        var price = model["modelPickerPriceCategory"u8].GetString().Replace('_', ' ');
        if (price.Length > 0)
        {
            _ = text.Append(CultureInfo.InvariantCulture, $"{(text.Length > 0 ? ", " : string.Empty)}{price} cost");
        }

        return text.Length == 0 ? string.Empty : $"{char.ToUpperInvariant(text[0])}{text.ToString(1, text.Length - 1)}";
    }
}
