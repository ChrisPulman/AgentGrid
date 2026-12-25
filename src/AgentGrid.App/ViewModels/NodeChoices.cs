// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Turns what an agent offers into lists with names that people know.</summary>
internal static class NodeChoices
{
    /// <summary>The entry that leaves the choice to the agent.</summary>
    internal const string OwnName = "Agent's default";

    /// <summary>The name some agents give to their own choice of a model.</summary>
    private const string DefaultId = "default";

    /// <summary>Comes after an effort that costs more than the usual ones.</summary>
    private const string Expensive = "Uses much more of the account.";

    /// <summary>Finds a model.</summary>
    /// <param name="models">The models of the agent.</param>
    /// <param name="value">The saved choice, or an empty string for the agent's own.</param>
    /// <returns>The model, or <see langword="null"/> when the agent does not list it or does not say which one it chooses by itself.</returns>
    internal static ModelInfo? Find(ModelInfo[] models, string value) =>
        value.Length > 0 ? Array.Find(models, model => model.Is(value)) : Array.Find(models, static model => model.IsDefault);

    /// <summary>Gives a saved choice the form the list uses.</summary>
    /// <param name="models">The models of the agent.</param>
    /// <param name="value">The saved choice.</param>
    /// <returns>The value in the list.</returns>
    internal static string Normalize(ModelInfo[] models, string value)
    {
        if (value.Length == 0 || value == DefaultId)
        {
            return string.Empty;
        }

        return Find(models, value) is { } model ? GetValue(model) : value;
    }

    /// <summary>Lists the models. A saved one stays, also when the agent does not list it at the moment.</summary>
    /// <param name="models">The models of the agent.</param>
    /// <param name="value">The saved choice.</param>
    /// <returns>The list. The agent's own choice comes first.</returns>
    internal static Choice[] ListModels(ModelInfo[] models, string value)
    {
        var own = Find(models, string.Empty);
        List<Choice> list = [CreateOwn(own is null or { Id: DefaultId } ? string.Empty : own.Name, own?.Description ?? string.Empty)];
        foreach (var model in models)
        {
            var choice = new Choice(GetValue(model), model.Name, model.Description);
            if (model.Id == DefaultId || list.Exists(item => item.Value == choice.Value))
            {
                continue;
            }

            list.Add(list.Exists(item => item.Name == choice.Name) ? choice with { Name = $"{model.Name} ({model.Id})" } : choice);
        }

        return Keep(list, new(value, value, models.Length == 0 ? string.Empty : "The agent does not list it at the moment."));
    }

    /// <summary>Lists the efforts of a model. A saved one stays, also when the model does not have it.</summary>
    /// <param name="model">The model, or <see langword="null"/> when it is not known.</param>
    /// <param name="value">The saved choice.</param>
    /// <returns>The list. The agent's own choice comes first.</returns>
    internal static Choice[] ListEfforts(ModelInfo? model, string value)
    {
        List<Choice> list = [CreateOwn(NameEffort(model?.DefaultEffort ?? string.Empty), string.Empty)];
        foreach (var effort in model?.Efforts ?? [])
        {
            list.Add(new(effort, NameEffort(effort), DescribeEffort(effort)));
        }

        return Keep(list, new(value, NameEffort(value), model is null ? string.Empty : "This model does not have it, so the agent uses its default."));
    }

    /// <summary>Gives an effort the name people know.</summary>
    /// <param name="effort">The effort.</param>
    /// <returns>The name.</returns>
    internal static string NameEffort(string effort) => effort switch
    {
        "" => string.Empty,
        "xhigh" => "Extra high",
        _ => $"{char.ToUpperInvariant(effort[0])}{effort[1..]}",
    };

    /// <summary>Describes an effort that surprises people who only know its name.</summary>
    /// <param name="effort">The effort.</param>
    /// <returns>The description, or an empty string.</returns>
    private static string DescribeEffort(string effort) => effort switch
    {
        "max" => $"Thinks longest. {Expensive}",
        "ultra" => $"Thinks longest and shares the work with helpers. {Expensive}",
        "persistent" => $"Goes on for hours and can do more than you asked. {Expensive}",
        _ => string.Empty,
    };

    /// <summary>Gets what the agent is asked for. The full name stays right when a newer version of the agent gives the short one to another model.</summary>
    /// <param name="model">The model.</param>
    /// <returns>The name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GetValue(ModelInfo model) => model.FullId.Length > 0 ? model.FullId : model.Id;

    /// <summary>Creates the entry that leaves the choice to the agent.</summary>
    /// <param name="name">What the agent chooses, or an empty string when nobody knows.</param>
    /// <param name="detail">What else there is to know.</param>
    /// <returns>The entry.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Choice CreateOwn(string name, string detail) => new(string.Empty, name.Length > 0 ? $"{OwnName} ({name})" : OwnName, detail);

    /// <summary>Adds the saved choice when it is missing.</summary>
    /// <param name="list">The list.</param>
    /// <param name="saved">The saved choice.</param>
    /// <returns>The complete list.</returns>
    private static Choice[] Keep(List<Choice> list, Choice saved)
    {
        if (!list.Exists(item => item.Value == saved.Value))
        {
            list.Add(saved);
        }

        return [.. list];
    }
}
