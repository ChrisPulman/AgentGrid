// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AgentGrid.Tests.Fakes;

/// <summary>Answers like the app server of Codex.</summary>
internal sealed class CodexScript
{
    /// <summary>The conversation of the run.</summary>
    internal const string Main = "main";

    /// <summary>An effort of the models.</summary>
    private const string Medium = "medium";

    /// <summary>The member with the number of a message.</summary>
    private const string Id = "id";

    /// <summary>What a model has that Codex shows only when it is asked for hidden ones.</summary>
    private const string Hidden = "\"hidden\":true";

    /// <summary>How many questions of the agent have no answer yet.</summary>
    private int _open;

    /// <summary>Gets the models.</summary>
    public string[] Models { get; init; } =
    [
        CreateModel("big", Medium, "low", Medium, "high").Replace("\"isDefault\":false", "\"isDefault\":true", StringComparison.Ordinal),
        CreateModel("small", "low", "low", Medium),
        CreateModel("reserve", "low", "low", "high").Replace("\"hidden\":false", Hidden, StringComparison.Ordinal),
        CreateModel("own", "low", "low", Medium, "high"),
    ];

    /// <summary>Gets how many models are in one part of the list.</summary>
    public int PageSize { get; init; } = 100;

    /// <summary>Gets a value indicating whether each part of the list says that there is one more.</summary>
    public bool IsEndless { get; init; }

    /// <summary>Gets the owner's settings.</summary>
    public string Config { get; init; } = "{}";

    /// <summary>Gets the account.</summary>
    public string Account { get; init; } = """{"account":{"type":"chatgpt"},"requiresOpenaiAuth":true}""";

    /// <summary>Gets what is left of the usage.</summary>
    public string Limits { get; init; } = """{"rateLimits":{}}""";

    /// <summary>Gets the call that fails, or an empty string.</summary>
    public string Broken { get; init; } = string.Empty;

    /// <summary>Gets what follows when a conversation is open.</summary>
    public string[] Opening { get; init; } = [];

    /// <summary>Gets what the turn reports.</summary>
    public string[] Turn { get; init; } = [];

    /// <summary>Gets what the turn reports when its questions are answered.</summary>
    public string[] Rest { get; init; } = [];

    /// <summary>Describes a model.</summary>
    /// <param name="id">The name.</param>
    /// <param name="effort">The effort it uses by itself.</param>
    /// <param name="efforts">The efforts it has.</param>
    /// <returns>The description.</returns>
    internal static string CreateModel(string id, string effort, params string[] efforts)
    {
        var list = string.Join(',', Array.ConvertAll(efforts, static item => $$"""{"reasoningEffort":"{{item}}","description":"x"}"""));
        var names = $"\"id\":\"{id}\",\"model\":\"{id}\",\"displayName\":\"{id}\"";
        return $$"""{ {{names}},"hidden":false,"isDefault":false,"supportedReasoningEfforts":[{{list}}],"defaultReasoningEffort":"{{effort}}"}""";
    }

    /// <summary>Answers a message.</summary>
    /// <param name="message">The message.</param>
    /// <returns>The lines.</returns>
    internal IEnumerable<string> Answer(JsonElement message)
    {
        if (!message.TryGetProperty("method", out var name))
        {
            _open--;
            return _open == 0 ? Rest : [];
        }

        var method = name.GetString()!;
        if (!message.TryGetProperty(Id, out var id))
        {
            return [];
        }

        if (method == Broken)
        {
            return [$$$"""{"id":{{{id}}},"error":{"code":-32600,"message":"{{{method}}} does not work"}}"""];
        }

        var result = CreateResult(method, message.GetProperty("params"));
        return [$$"""{"id":{{id}},"result":{{result}}}""", .. Follow(method)];
    }

    /// <summary>Checks whether a line needs an answer.</summary>
    /// <param name="line">The line.</param>
    /// <returns>Whether it does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsQuestion(string line) => JsonElement.Parse(line).TryGetProperty(Id, out _);

    /// <summary>Creates the result of a call.</summary>
    /// <param name="method">The call.</param>
    /// <param name="parameters">Its parameters.</param>
    /// <returns>The result.</returns>
    private string CreateResult(string method, JsonElement parameters) => method switch
    {
        "account/read" => Account,
        "account/rateLimits/read" => Limits,
        "skills/list" => """{"data":[{"cwd":"x","skills":[{"name":"fix-tests","description":"Fixes them","enabled":true,"path":"/skills/repair/SKILL.md"}]}]}""",
        "model/list" => ListModels(parameters),
        "config/read" => $$$"""{"config":{{{Config}}},"origins":{}}""",
        "thread/start" or "thread/resume" => $$$"""{"thread":{"id":"{{{Main}}}"}}""",
        _ => "{}",
    };

    /// <summary>Lists a part of the models.</summary>
    /// <param name="parameters">What is asked for.</param>
    /// <returns>The part.</returns>
    private string ListModels(JsonElement parameters)
    {
        var isAll = parameters.TryGetProperty("includeHidden", out var hidden) && hidden.GetBoolean();
        var models = isAll ? Models : Array.FindAll(Models, static model => !model.Contains(Hidden, StringComparison.Ordinal));
        var start = parameters.TryGetProperty("cursor", out var cursor) ? int.Parse(cursor.GetString()!, CultureInfo.InvariantCulture) : 0;
        var end = Math.Min(start + PageSize, models.Length);
        var next = IsEndless || end < models.Length ? $"\"{(IsEndless ? start : end)}\"" : "null";
        return $$"""{"data":[{{string.Join(',', models[start..end])}}],"nextCursor":{{next}}}""";
    }

    /// <summary>Gets what follows the answer to a call.</summary>
    /// <param name="method">The call.</param>
    /// <returns>The lines.</returns>
    private string[] Follow(string method)
    {
        if (method is not ("turn/start" or "thread/compact/start"))
        {
            return method.StartsWith("thread/", StringComparison.Ordinal) ? Opening : [];
        }

        _open = Array.FindAll(Turn, IsQuestion).Length;
        return Turn;
    }
}
