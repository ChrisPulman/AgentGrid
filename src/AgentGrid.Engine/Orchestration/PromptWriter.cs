// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Writes what an orchestrator and its nodes are told.</summary>
/// <param name="state">The task.</param>
/// <param name="hosts">The hosts.</param>
internal sealed class PromptWriter(TaskState state, PeerHosts hosts)
{
    /// <summary>The most characters of one result to pass on.</summary>
    private const int MaxResult = 40_000;

    /// <summary>The standing instructions of an orchestrator.</summary>
    private const string Rules = """
        You are the Orchestrator of an AgentGrid. You are responsible for completing the user's task.
        Other AI agents, called nodes, can work for you at the same time. Each message lists them and says which are ready.

        To give work to nodes, end your answer with exactly one block like this and then stop:
        ```agentgrid
        {"tasks":[{"id":"api","title":"Short title","node":"n1","after":[],"prompt":"Complete instructions"}]}
        ```
        AgentGrid runs these sub-tasks and sends you their results as the next message. You can then hand out more work.

        - Leave "node" out to let AgentGrid choose a node. Use "me" for work that needs your own files.
        - List ids in "after" when a sub-task needs the results of others. AgentGrid adds those results to its prompt.
        - A node knows nothing about this conversation. Its prompt must contain everything it needs, including what to answer.
        - A node on another computer cannot see your files. Put what it needs in the prompt and ask for the full result, such as a patch.
        - Nodes on the same computer share its files. Never let two of them change the same files at the same time.
        - Do small tasks yourself, and do everything yourself when no node is ready.
        - If a node is lost or runs out of usage, AgentGrid gives its work to another node or to you.
        - Check the results. When the whole task is complete, answer the user without such a block.
        """;

    /// <summary>Writes the standing instructions of the leader.</summary>
    /// <returns>The instructions.</returns>
    internal string WriteInstructions() =>
        state.Leader.Instructions.Length > 0 ? $"{Rules}{Environment.NewLine}{Environment.NewLine}{state.Leader.Instructions}" : Rules;

    /// <summary>Writes the leader's next message.</summary>
    /// <returns>The message.</returns>
    internal string WriteTurn()
    {
        var text = new StringBuilder();
        if (!state.IsBriefed)
        {
            WriteTask(text);
        }

        WriteResults(text, onlyNew: state.IsBriefed);
        if (state.Note.Length > 0)
        {
            _ = text.AppendLine(state.Note).AppendLine();
        }

        if (state.IsBriefed && text.Length == 0)
        {
            _ = text.AppendLine("You were interrupted. Continue where you stopped.").AppendLine();
        }

        WriteNodes(text);
        return text.ToString();
    }

    /// <summary>Writes the instructions of a sub-task, with the results it builds on.</summary>
    /// <param name="task">The sub-task.</param>
    /// <returns>The instructions.</returns>
    internal string WriteSubTask(SubTaskState task)
    {
        if (task.After.Length == 0)
        {
            return task.Prompt;
        }

        var text = new StringBuilder(task.Prompt).AppendLine().AppendLine();
        foreach (var id in task.After)
        {
            if (state.Find(id) is { } source)
            {
                WriteResult(text, source);
            }
        }

        return text.ToString();
    }

    /// <summary>Writes one result.</summary>
    /// <param name="text">The target.</param>
    /// <param name="task">The sub-task.</param>
    private static void WriteResult(StringBuilder text, SubTaskState task)
    {
        var state = task.Phase == SubTaskPhase.Done ? "Result" : "FAILED";
        _ = text.Append(CultureInfo.InvariantCulture, $"# {state} of {task.Id}: {task.Title}");
        _ = text.AppendLine(task.Worker is null ? string.Empty : $" (by {task.Worker.Name})");
        if (task.Result.Length > MaxResult)
        {
            _ = text.AppendLine("(The start of this result was cut.)");
        }

        _ = text.Append(task.Result.AsSpan(Math.Max(0, task.Result.Length - MaxResult))).AppendLine().AppendLine();
    }

    /// <summary>Writes the user's request.</summary>
    /// <param name="text">The target.</param>
    private void WriteTask(StringBuilder text)
    {
        if (state.Session.Length == 0 && state.Request.History.Length > 0)
        {
            _ = text.AppendLine("# Conversation so far").AppendLine(state.Request.History).AppendLine();
        }

        _ = text.AppendLine("# Task").AppendLine(state.Request.Prompt).AppendLine();
        if (state.SubTasks.Count > 0)
        {
            _ = text.AppendLine("Another orchestrator started this task and was lost. Build on the results below, and check files before you change them.").AppendLine();
        }
    }

    /// <summary>Writes the results of sub-tasks.</summary>
    /// <param name="text">The target.</param>
    /// <param name="onlyNew">Whether to leave out results the leader has seen.</param>
    private void WriteResults(StringBuilder text, bool onlyNew)
    {
        foreach (var task in state.SubTasks)
        {
            if (task.IsClosed && !(onlyNew && task.IsReported))
            {
                WriteResult(text, task);
            }
        }
    }

    /// <summary>Writes the list of nodes.</summary>
    /// <param name="text">The target.</param>
    private void WriteNodes(StringBuilder text)
    {
        _ = text.AppendLine("# Nodes");
        var number = 0;
        foreach (var worker in state.Request.Workers)
        {
            number++;
            if (!worker.IsSameNode(state.Leader))
            {
                WriteNode(text, $"n{number}", worker);
            }
        }

        WriteNode(text, PlanParser.SelfLabel, state.Leader);
    }

    /// <summary>Writes one node.</summary>
    /// <param name="text">The target.</param>
    /// <param name="label">The label the plan uses.</param>
    /// <param name="node">The node.</param>
    private void WriteNode(StringBuilder text, string label, NodeProfile node)
    {
        var host = hosts.Find(node.HostId);
        var problem = host is null ? "its host is not part of this grid" : host.DescribeProblem(node.InstallationId);
        var place = node.HostId == state.Leader.HostId ? "this computer" : $"another computer, {host?.Member.Name}";
        _ = text.Append(CultureInfo.InvariantCulture, $"- {label}: {node.Name} on {place}, access {node.Permission}");
        if (node.Model.Length > 0)
        {
            _ = text.Append(CultureInfo.InvariantCulture, $", model {node.Model}");
        }

        if (node.WorkingDirectory.Length > 0)
        {
            _ = text.Append(CultureInfo.InvariantCulture, $", folder {node.WorkingDirectory}");
        }

        _ = text.AppendLine(problem.Length == 0 ? ". Ready." : $". Not ready: {problem}.");
    }
}
