// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Finds the plan in an orchestrator's answer.</summary>
internal static class PlanParser
{
    /// <summary>The start of a plan.</summary>
    internal const string Fence = "```agentgrid";

    /// <summary>The label of the orchestrator's own node.</summary>
    internal const string SelfLabel = "me";

    /// <summary>The most sub-tasks in one plan.</summary>
    private const int MaxTasks = 50;

    /// <summary>Reads the last plan of an answer.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="state">The task, whose nodes the plan names.</param>
    /// <param name="tasks">The sub-tasks, or <see langword="null"/> when there is no usable plan.</param>
    /// <param name="questions">What only the user can decide.</param>
    /// <param name="stops">The sub-tasks that are not needed any more.</param>
    /// <returns>What is wrong with the plan, or an empty string.</returns>
    internal static string Read(string answer, TaskState state, out List<SubTaskState>? tasks, out AgentQuestion[] questions, out string[] stops)
    {
        (tasks, questions, stops) = (null, [], []);
        var start = answer.LastIndexOf(Fence, StringComparison.Ordinal);
        if (start < 0)
        {
            return string.Empty;
        }

        var json = answer.AsSpan(start + Fence.Length);
        var end = json.LastIndexOf("```", StringComparison.Ordinal);
        if (!TryDeserialize(end < 0 ? json : json[..end], out var plan, out var problem))
        {
            return problem;
        }

        questions = ListQuestions(plan.Questions ?? []);
        stops = plan.Stop ?? [];
        var items = plan.Tasks ?? [];
        return questions.Length + stops.Length > 0 && items.Length == 0 ? string.Empty : CreateTasks(items, state, out tasks);
    }

    /// <summary>Creates the sub-tasks of a plan.</summary>
    /// <param name="items">What the orchestrator wrote.</param>
    /// <param name="state">The task.</param>
    /// <param name="tasks">The sub-tasks, or <see langword="null"/>.</param>
    /// <returns>What is wrong, or an empty string.</returns>
    private static string CreateTasks(PlannedTask[] items, TaskState state, out List<SubTaskState>? tasks)
    {
        tasks = null;
        if (items is not { Length: > 0 and <= MaxTasks })
        {
            return $"A plan needs 1 to {MaxTasks} tasks.";
        }

        var found = new List<SubTaskState>(items.Length);
        foreach (var item in items)
        {
            if (string.IsNullOrWhiteSpace(item.Prompt))
            {
                return "Every task needs a prompt.";
            }

            found.Add(Create(item, state, found.Count + 1));
        }

        tasks = found;
        return string.Empty;
    }

    /// <summary>Reads the JSON of a plan.</summary>
    /// <param name="json">The JSON.</param>
    /// <param name="plan">The plan.</param>
    /// <param name="problem">What is wrong with it.</param>
    /// <returns>Whether the plan is valid.</returns>
    private static bool TryDeserialize(ReadOnlySpan<char> json, [NotNullWhen(true)] out TaskPlan? plan, out string problem)
    {
        problem = string.Empty;
        try
        {
            plan = JsonSerializer.Deserialize(json, EngineJsonContext.Default.TaskPlan) ?? new([]);
            return true;
        }
        catch (JsonException exception)
        {
            plan = null;
            problem = $"The plan is not valid JSON: {exception.Message}";
            return false;
        }
    }

    /// <summary>Creates the cards for the user.</summary>
    /// <param name="items">What the orchestrator wrote.</param>
    /// <returns>The questions that can be shown.</returns>
    private static AgentQuestion[] ListQuestions(PlannedQuestion[] items)
    {
        items = Array.FindAll(items, static item => !string.IsNullOrWhiteSpace(item.Question));
        return Array.ConvertAll(items, static item => new AgentQuestion(item.Title ?? string.Empty, item.Question!, item.Multiple, ListOptions(item.Options ?? [])));
    }

    /// <summary>Lists the answers to choose from, with the recommended ones first.</summary>
    /// <param name="items">What the orchestrator wrote.</param>
    /// <returns>The answers.</returns>
    private static QuestionOption[] ListOptions(PlannedOption[] items)
    {
        items = Array.FindAll(items, static item => !string.IsNullOrWhiteSpace(item.Label));
        PlannedOption[] ordered = [.. Array.FindAll(items, static item => item.Recommended), .. Array.FindAll(items, static item => !item.Recommended)];
        return Array.ConvertAll(ordered, static item => new QuestionOption(item.Label!, item.Recommended ? $"Recommended. {item.Description}".TrimEnd() : item.Description ?? string.Empty));
    }

    /// <summary>Creates a sub-task.</summary>
    /// <param name="item">The planned task.</param>
    /// <param name="state">The task.</param>
    /// <param name="number">Its place in the plan.</param>
    /// <returns>The sub-task.</returns>
    private static SubTaskState Create(PlannedTask item, TaskState state, int number)
    {
        var id = string.IsNullOrWhiteSpace(item.Id) ? number.ToString(CultureInfo.InvariantCulture) : item.Id;
        var title = string.IsNullOrWhiteSpace(item.Title) ? id : item.Title;
        return new()
        {
            Id = id,
            Title = title,
            Prompt = item.Prompt!,
            Preferred = FindNode(item.Node, state),
            After = item.After ?? [],
            Tools = item.Tools ?? [],
            EstimatedMinutes = item.EstimatedMinutes,
            UseLowerCostModel = item.UseLowerCostModel,
        };
    }

    /// <summary>Finds the node with a label.</summary>
    /// <param name="label">The label, such as n1.</param>
    /// <param name="state">The task.</param>
    /// <returns>The node, or <see langword="null"/> when the label names none.</returns>
    private static NodeProfile? FindNode(string? label, TaskState state)
    {
        if (string.Equals(label, SelfLabel, StringComparison.OrdinalIgnoreCase))
        {
            return state.Leader;
        }

        var workers = state.Request.Workers;
        return label is ['n' or 'N', .. var digits] && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 && number <= workers.Length
            ? workers[number - 1]
            : null;
    }
}
