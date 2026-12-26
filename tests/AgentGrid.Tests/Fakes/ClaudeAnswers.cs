// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests.Fakes;

/// <summary>Answers the questions about Claude Code itself, as the real program does.</summary>
/// <param name="own">The exact name of the model that the settings of the user choose.</param>
/// <param name="models">The models it offers.</param>
internal sealed class ClaudeAnswers(string own, ModelInfo[] models)
{
    /// <summary>What stands between the columns of a table with models.</summary>
    private const string Column = " | ";

    /// <summary>The model in use.</summary>
    private string _current = own;

    /// <summary>Gets how the user is signed in.</summary>
    public string TokenSource { get; init; } = "claude.ai";

    /// <summary>Gets the model that the program does not accept, or an empty string.</summary>
    public string Refused { get; init; } = string.Empty;

    /// <summary>Gets the number of questions about the settings that get an answer.</summary>
    public int Answers { get; init; } = int.MaxValue;

    /// <summary>Gets a value indicating whether the program says nothing to the other ones, instead of refusing them.</summary>
    public bool IsSilent { get; init; }

    /// <summary>Gets the number of questions about the settings so far.</summary>
    public int Questions { get; private set; }

    /// <summary>Gets the answer to the question about the usage.</summary>
    public string Usage { get; init; } = """{"type":"control_response","response":{"subtype":"error","request_id":"ID","error":"Unsupported control request subtype: get_usage"}}""";

    /// <summary>Reads models from a table with the columns id, exact name, name, description, efforts, own effort and Ultracode.</summary>
    /// <param name="table">The table, with a line for each model.</param>
    /// <returns>The models.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static ModelInfo[] Read(string table) => Array.ConvertAll(table.ReplaceLineEndings("\n").Split('\n'), static line =>
    {
        var parts = line.Split(Column);
        var efforts = parts[4].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return new ModelInfo(parts[0], parts[2], parts[3], IsDefault: false, efforts) { FullId = parts[1], DefaultEffort = parts[5], HasUltracode = bool.Parse(parts[6]) };
    });

    /// <summary>Answers a message.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The lines.</returns>
    internal IEnumerable<string> Answer(JsonElement message)
    {
        if (!message.TryGetProperty("request", out var request))
        {
            return [];
        }

        var id = message.GetProperty("request_id").GetString()!;
        return request.GetProperty("subtype").GetString() switch
        {
            "initialize" => [Reply(id, new { commands = Array.Empty<string>(), models = Array.ConvertAll(models, Describe), account = new { tokenSource = TokenSource } })],
            "apply_flag_settings" => Choose(id, request.GetProperty("settings").GetProperty("model").GetString()!),
            "get_settings" => Ask(id),
            "get_usage" => [Usage.Replace("ID", id, StringComparison.Ordinal)],
            _ => [],
        };
    }

    /// <summary>Writes an answer.</summary>
    /// <param name="id">The question.</param>
    /// <param name="content">The answer.</param>
    /// <returns>The line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Reply(string id, object content) =>
        JsonSerializer.Serialize(new { type = "control_response", response = new { subtype = "success", request_id = id, response = content } });

    /// <summary>Describes a model. One without efforts has no list of them.</summary>
    /// <param name="model">The model.</param>
    /// <returns>The description.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static object Describe(ModelInfo model) => model.Efforts.Length > 0
        ? new { value = model.Id, resolvedModel = model.FullId, displayName = model.Name, description = model.Description, supportsEffort = true, supportedEffortLevels = model.Efforts }
        : new { value = model.Id, resolvedModel = model.FullId, displayName = model.Name, description = model.Description };

    /// <summary>Changes the model in use.</summary>
    /// <param name="id">The question.</param>
    /// <param name="model">The model.</param>
    /// <returns>The lines.</returns>
    private string[] Choose(string id, string model)
    {
        if (model != Refused)
        {
            _current = Array.Find(models, item => item.Id == model)!.FullId;
        }

        return [Reply(id, new { })];
    }

    /// <summary>Tells the settings in use.</summary>
    /// <param name="id">The question.</param>
    /// <returns>The lines.</returns>
    private string[] Ask(string id)
    {
        Questions++;
        if (Questions > Answers)
        {
            return IsSilent
                ? []
                : [$$$"""{"type":"control_response","response":{"subtype":"error","request_id":"{{{id}}}","error":"Unsupported control request subtype: get_settings"}}"""];
        }

        var model = Array.Find(models, item => item.FullId == _current);
        var effort = string.IsNullOrEmpty(model?.DefaultEffort) ? null : model.DefaultEffort;
        return [Reply(id, new { applied = new { model = _current, effort, ultracode = false, ultracodeAvailable = model?.HasUltracode ?? false } })];
    }
}
