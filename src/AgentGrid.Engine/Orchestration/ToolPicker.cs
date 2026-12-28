// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Describes the skills and MCP servers of a node in few words. Some agents have hundreds of skills.</summary>
internal static class ToolPicker
{
    /// <summary>The most skills to describe.</summary>
    private const int MaxDescribed = 8;

    /// <summary>The longest description of a skill.</summary>
    private const int MaxDescription = 160;

    /// <summary>The most skills to name.</summary>
    private const int MaxNamed = 40;

    /// <summary>The shortest word that says something about a subject.</summary>
    private const int MinWord = 4;

    /// <summary>How much more a word in a name counts than one in a description.</summary>
    private const int NameWeight = 3;

    /// <summary>Identifies either the task bridge or the ReactiveMemory family.</summary>
    /// <param name="tool">The name from the plan.</param>
    /// <returns>Whether this task can supply the tool through mediation.</returns>
    internal static bool IsSharedMemory(string tool) => ToolFamily.IsSame(tool, "agentgrid_memory") || ToolFamily.IsSame(tool, "ReactiveMemory");

    /// <summary>Describes the skills and servers of an agent.</summary>
    /// <param name="text">Receives the description.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="subject">What the task is about. Skills that fit it come first.</param>
    internal static void Describe(StringBuilder text, AgentInstallation agent, string subject)
    {
        if (agent.Servers.Length > 0)
        {
            _ = text.Append("  MCP servers: ").AppendJoin(", ", agent.Servers).AppendLine();
        }

        if (agent.Skills.Length == 0)
        {
            return;
        }

        var (fitting, others) = Split(agent.Skills, FindWords(subject));
        _ = text.Append("  Skills: ").AppendJoin("; ", fitting);
        var room = Math.Min(others.Count, MaxNamed - fitting.Count);
        _ = text.Append(fitting.Count > 0 && room > 0 ? "; " : string.Empty).AppendJoin(", ", others[..room]);
        _ = text.AppendLine(others.Count > room ? $" and {others.Count - room} more" : string.Empty);
    }

    /// <summary>Tells an agent which skills and servers to use. Those it does not have are left out.</summary>
    /// <param name="text">Receives the instruction.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="tools">The names.</param>
    internal static void Request(StringBuilder text, AgentInstallation? agent, string[] tools)
    {
        foreach (var tool in ToolFamily.Distinct(tools))
        {
            // The agent gets the names that it knows, not the ones of another node.
            var skills = Array.ConvertAll(Array.FindAll(agent?.Skills ?? [], skill => ToolFamily.IsSame(skill.Name, tool)), static skill => $"{skill.Name} (a skill)");
            var servers = Array.ConvertAll(Array.FindAll(agent?.Servers ?? [], server => ToolFamily.IsSame(server, tool)), static server => $"{server} (an MCP server)");
            string[] names = [.. skills, .. servers];
            _ = names.Length > 0 ? text.Append("Use ").AppendJoin(" and ", names).AppendLine(" where it helps.") : text;
        }
    }

    /// <summary>Finds the words that say what a text is about.</summary>
    /// <param name="subject">The text.</param>
    /// <returns>The words.</returns>
    private static HashSet<string> FindWords(string subject)
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var start = 0;
        for (var index = 0; index <= subject.Length; index++)
        {
            if (index < subject.Length && char.IsLetterOrDigit(subject[index]))
            {
                continue;
            }

            if (index - start >= MinWord)
            {
                _ = words.Add(subject[start..index]);
            }

            start = index + 1;
        }

        return words;
    }

    /// <summary>Separates the skills that fit the subject.</summary>
    /// <param name="skills">The skills.</param>
    /// <param name="words">The words of the subject.</param>
    /// <returns>Descriptions of the skills that fit best, and the names of the others.</returns>
    private static (List<string> Fitting, List<string> Others) Split(SkillInfo[] skills, HashSet<string> words)
    {
        // Skills that fit equally well keep the order of the agent.
        var sorted = new List<(int Score, int Order, SkillInfo Skill)>(skills.Length);
        for (var index = 0; index < skills.Length; index++)
        {
            sorted.Add((Score(skills[index], words), index, skills[index]));
        }

        sorted.Sort(static (left, right) => left.Score == right.Score ? left.Order.CompareTo(right.Order) : right.Score.CompareTo(left.Score));
        var fitting = new List<string>();
        var others = new List<string>();
        foreach (var (score, _, skill) in sorted)
        {
            if (score > 0 && fitting.Count < MaxDescribed)
            {
                fitting.Add($"{skill.Name} ({skill.Description.AsSpan(0, Math.Min(skill.Description.Length, MaxDescription))})");
            }
            else
            {
                others.Add(skill.Name);
            }
        }

        return (fitting, others);
    }

    /// <summary>Rates how well a skill fits a subject.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="words">The words of the subject.</param>
    /// <returns>The rating, which is zero when it does not fit.</returns>
    private static int Score(SkillInfo skill, HashSet<string> words)
    {
        var score = 0;
        foreach (var word in words)
        {
            score += skill.Name.Contains(word, StringComparison.OrdinalIgnoreCase) ? NameWeight : 0;
            score += skill.Description.Contains(word, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }

        return score;
    }
}
