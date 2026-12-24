// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Keeps the settings an agent offers for its session.</summary>
internal sealed class AcpOptions
{
    /// <summary>The category and the usual name of the model.</summary>
    private const string ModelCategory = "model";

    /// <summary>The category and the usual name of the mode.</summary>
    private const string ModeCategory = "mode";

    /// <summary>The category of the effort.</summary>
    private const string EffortCategory = "thought_level";

    /// <summary>The value of a switch that is on.</summary>
    private const string On = "on";

    /// <summary>The names under which agents offer the effort.</summary>
    private static readonly string[] _effortNames = ["reasoning_effort", "effort", "effortLevel"];

    /// <summary>The switches that stop an agent from asking.</summary>
    private static readonly string[] _trustNames = ["allow_all", "autopilot"];

    /// <summary>The modes in which an agent does not ask.</summary>
    private static readonly string[] _trustingModes = ["yolo", "auto", "auto_edit", "autopilot", "full-access", "bypassPermissions", "acceptEdits"];

    /// <summary>The modes in which an agent works and asks, best first.</summary>
    private static readonly string[] _askingModes = ["default", "ask", "agent", "build"];

    /// <summary>The modes in which an agent plans.</summary>
    private static readonly string[] _planningModes = ["plan", "read-only"];

    /// <summary>The options in the agent's order.</summary>
    private AcpOption[] _options = [];

    /// <summary>The model in the older form.</summary>
    private AcpOption? _model;

    /// <summary>The mode in the older form.</summary>
    private AcpOption? _mode;

    /// <summary>Gets the model.</summary>
    public AcpOption? Model => Find(ModelCategory, [ModelCategory]) ?? _model;

    /// <summary>Gets the effort.</summary>
    public AcpOption? Effort => Find(EffortCategory, _effortNames);

    /// <summary>Gets the name of the member with the values of an option.</summary>
    private static ReadOnlySpan<byte> ChoicesMember => "options"u8;

    /// <summary>Gets the mode.</summary>
    private AcpOption? Mode => Find(ModeCategory, [ModeCategory]) ?? _mode;

    /// <summary>Reads the settings from an answer or a report. What it does not mention stays.</summary>
    /// <param name="source">The answer.</param>
    internal void Read(JsonCursor source)
    {
        if (source["configOptions"u8].Exists)
        {
            _options = ReadOptions(source["configOptions"u8]);
        }

        var models = source["models"u8];
        if (models.Exists)
        {
            _model = new(AcpOption.SetModel, ModelCategory, ModelCategory, models["currentModelId"u8].GetString(), ReadChoices(models["availableModels"u8], "modelId"u8));
        }

        var modes = source["modes"u8];
        if (modes.Exists)
        {
            _mode = new(AcpOption.SetMode, ModeCategory, ModeCategory, modes["currentModeId"u8].GetString(), ReadChoices(modes["availableModes"u8], JsonNames.Id));
        }
    }

    /// <summary>Describes the models.</summary>
    /// <returns>The models.</returns>
    internal ModelInfo[] ListModels()
    {
        if (Model is not { } model)
        {
            return [];
        }

        var efforts = Effort is { } effort ? Array.ConvertAll(effort.Choices, static choice => choice.Value) : [];
        return Array.ConvertAll(model.Choices, choice => new ModelInfo(choice.Value, choice.Name, choice.Description, choice.Value == model.Current, efforts));
    }

    /// <summary>Lists what has to change so that the agent asks before it acts.</summary>
    /// <param name="access">The access of the run.</param>
    /// <returns>The options and their new values.</returns>
    internal List<(AcpOption Option, string Value)> ListAccessChanges(AcpAccess access)
    {
        var changes = new List<(AcpOption Option, string Value)>();
        if (access.IsFull)
        {
            return changes;
        }

        foreach (var option in _options)
        {
            if (option.Current == On && _trustNames.Contains(option.Id))
            {
                changes.Add((option, "off"));
            }
        }

        if (Mode is { } mode && ChooseMode(mode, access) is { } wanted && wanted != mode.Current)
        {
            changes.Add((mode, wanted));
        }

        return changes;
    }

    /// <summary>Chooses the mode that fits the access. A mode that asks is left as the owner has set it.</summary>
    /// <param name="mode">The mode.</param>
    /// <param name="access">The access of the run.</param>
    /// <returns>The mode, or null when it need not change.</returns>
    private static string? ChooseMode(AcpOption mode, AcpAccess access)
    {
        var plan = access.IsReadOnly ? mode.FindNamed(_planningModes) : null;
        return plan is null && mode.IsOneOf(_trustingModes) ? mode.FindNamed(_askingModes) : plan;
    }

    /// <summary>Reads a list of options.</summary>
    /// <param name="list">The list.</param>
    /// <returns>The options that have a list of values.</returns>
    private static AcpOption[] ReadOptions(JsonCursor list)
    {
        var options = new List<AcpOption>();
        while (list.MoveNext(out var item))
        {
            if (item[ChoicesMember].Token == JsonTokenType.StartArray)
            {
                options.Add(new(
                    AcpOption.SetOption,
                    item[JsonNames.Id].GetString(),
                    item["category"u8].GetString(),
                    item["currentValue"u8].GetString(),
                    ReadChoices(item[ChoicesMember], "value"u8)));
            }
        }

        return [.. options];
    }

    /// <summary>Reads the values of an option. They can be in groups.</summary>
    /// <param name="list">The list.</param>
    /// <param name="name">The name of the member with the value.</param>
    /// <returns>The values.</returns>
    private static AcpChoice[] ReadChoices(JsonCursor list, ReadOnlySpan<byte> name)
    {
        var choices = new List<AcpChoice>();
        while (list.MoveNext(out var item))
        {
            if (item[ChoicesMember].Token == JsonTokenType.StartArray)
            {
                choices.AddRange(ReadChoices(item[ChoicesMember], name));
                continue;
            }

            var value = item[name].GetString();
            var title = item["name"u8].GetString();
            choices.Add(new(value, title.Length > 0 ? title : value, item["description"u8].GetString()));
        }

        return [.. choices];
    }

    /// <summary>Finds an option by its category, or by one of its usual names.</summary>
    /// <param name="category">The category.</param>
    /// <param name="names">The names.</param>
    /// <returns>The option, or null when the agent does not have it.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private AcpOption? Find(string category, string[] names) =>
        Array.Find(_options, option => option.Category == category) ?? Array.Find(_options, option => names.Contains(option.Id));
}
