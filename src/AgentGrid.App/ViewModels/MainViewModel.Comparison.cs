// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Dispatches parallel alternatives without worker results flowing into the source.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Lists ready installations with access to the source checkout.</summary>
    /// <param name="source">The source conversation.</param>
    /// <returns>The explicit choices.</returns>
    internal CandidateViewModel[] ListCandidates(ThreadViewModel source)
    {
        var choices = new List<CandidateViewModel>();
        if (source.Project?.FindFolder(source.HostId).Length > 0)
        {
            foreach (var node in Orchestrators)
            {
                if (node.HostId != source.HostId || !node.IsReady || node.Agent.IsHosted)
                {
                    continue;
                }

                var profile = node.ToProfile();
                var label = profile.Model.Length == 0 ? node.FullName : $"{node.FullName} · {profile.Model}";
                choices.Add(new(this, label, profile));
            }
        }

        return [.. choices];
    }

    /// <summary>Restores the latest comparison without trusting any previously approved preview.</summary>
    /// <param name="source">The source conversation.</param>
    /// <returns>The retained alternatives.</returns>
    internal CandidateViewModel[] FindComparison(ThreadViewModel source)
    {
        var latest = Guid.Empty;
        var retained = new List<ThreadViewModel>();
        foreach (var thread in Threads)
        {
            if (thread.Origin is not { } origin || origin.ComparisonId == Guid.Empty || !_threads.TryGetValue(origin.TaskId, out var parent) || parent != source)
            {
                continue;
            }

            if (origin.ComparisonId.CompareTo(latest) > 0)
            {
                latest = origin.ComparisonId;
                retained.Clear();
            }

            if (origin.ComparisonId == latest)
            {
                retained.Add(thread);
            }
        }

        retained.Sort(static (left, right) => left.Origin!.CandidateOrder.CompareTo(right.Origin!.CandidateOrder));
        return retained.ConvertAll(thread =>
        {
            var candidate = new CandidateViewModel(this, thread.Origin!.CandidateName, null);
            candidate.Attach(thread);
            return candidate;
        }).ToArray();
    }

    /// <summary>Captures a single base before starting work on independent branches.</summary>
    /// <param name="source">The source conversation.</param>
    /// <param name="choices">The selected profiles.</param>
    /// <param name="prompt">The shared request.</param>
    /// <returns>A status message.</returns>
    internal async Task<string> CompareAsync(ThreadViewModel source, CandidateViewModel[] choices, string prompt)
    {
        if (!CanCompare(source) || FindHost(source.HostId) is not { IsOnline: true } host)
        {
            return "Wait for the source task to finish and reopen it on a connected project.";
        }

        var folder = source.Project?.FindFolder(source.HostId) ?? string.Empty;
        if (folder.Length == 0)
        {
            return "Choose a project with a checkout on the leading host.";
        }

        IsSending = true;
        try
        {
            var origin = new ConversationBranch(source.TaskId, source.Title, source.HostId, folder, string.Empty, string.Empty);
            var start = await HostCalls.RunProjectAsync(host.Link, new(ProjectAction.PrepareComparison, folder), CancellationToken.None);
            var problem = ComparisonProblem(start);
            if (problem.Length > 0)
            {
                return problem;
            }

            origin = origin with { ComparisonId = Guid.CreateVersion7(), ComparisonBase = start.ComparisonBase, SourceFolder = start.Folder };
            var started = 0;
            for (var index = 0; index < choices.Length; index++)
            {
                var candidate = choices[index];
                await DispatchCandidateAsync(host, origin with { CandidateOrder = index }, candidate, prompt);
                if (candidate.HasThread)
                {
                    started++;
                }
            }

            return $"Started {started} of {choices.Length} candidates. Base {start.ComparisonBase}.";
        }
        finally
        {
            IsSending = false;
        }
    }

    /// <summary>Reviews a completed task or stages its previously reviewed tree.</summary>
    /// <param name="thread">The retained experiment.</param>
    /// <param name="tree">The approved tree, or empty to preview.</param>
    /// <returns>The project reply.</returns>
    internal async Task<ProjectAnswer> ReviewCandidateAsync(ThreadViewModel thread, string tree)
    {
        var problem = DescribeCleanupDuty(thread);
        if (problem.Length > 0)
        {
            return new() { Problem = problem };
        }

        if (thread.Origin is not { ComparisonBase.Length: > 0 } origin || FindHost(origin.HostId) is not { IsOnline: true } host || !Threads.Contains(thread))
        {
            return new() { Problem = "Reconnect the original host and open the retained candidate." };
        }

        var action = tree.Length > 0 ? ProjectAction.ApplyCandidate : ProjectAction.PreviewCandidate;
        var command = new ProjectCommand(action, origin.SourceFolder) { Target = origin.TargetFolder, Name = origin.Branch, ComparisonBase = origin.ComparisonBase, CandidateTree = tree };
        return await HostCalls.RunProjectAsync(host.Link, command, CancellationToken.None);
    }

    /// <summary>Requires an explicit response from a comparison-aware host.</summary>
    /// <param name="start">The preparation result.</param>
    /// <returns>The reported problem or an empty string.</returns>
    private static string ComparisonProblem(ProjectAnswer start)
    {
        if (start.Problem.Length > 0)
        {
            return start.Problem;
        }

        return start.ComparisonBase.Length == 0 || start.Folder.Length == 0 ? "Update this host to support comparisons." : string.Empty;
    }

    /// <summary>Checks the original conversation before starting a comparison.</summary>
    /// <param name="source">The selected conversation.</param>
    /// <returns>Whether dispatch can start.</returns>
    private bool CanCompare(ThreadViewModel source) => !IsSending && !source.IsActive && Selected == source;

    /// <summary>Ensures the selected account and model still match.</summary>
    /// <param name="leader">The original selection.</param>
    /// <param name="hostId">The source computer.</param>
    /// <returns>Whether the installation is still ready.</returns>
    private bool IsCandidateReady(NodeProfile leader, Guid hostId)
    {
        foreach (var node in Orchestrators)
        {
            if (node.IsReady && !node.Agent.IsHosted && node.HostId == hostId && node.ToProfile() == leader)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Creates one worktree and submits one task without waiting for other providers to finish.</summary>
    /// <param name="host">The computer owning the repository.</param>
    /// <param name="origin">The pinned starting point.</param>
    /// <param name="candidate">The selected profile.</param>
    /// <param name="prompt">The common request.</param>
    /// <returns>The individual dispatch.</returns>
    private async Task DispatchCandidateAsync(HostViewModel host, ConversationBranch origin, CandidateViewModel candidate, string prompt)
    {
        var id = Guid.NewGuid();
        var branch = $"{BranchWorktrees.Prefix}{id:N}";
        var target = $"{origin.SourceFolder}-ag-{id:N}";
        candidate.Folder = target;
        var command = new ProjectCommand(ProjectAction.CreateCandidate, origin.SourceFolder) { Target = target, Name = branch, ComparisonBase = origin.ComparisonBase };
        try
        {
            var created = await HostCalls.RunProjectAsync(host.Link, command, CancellationToken.None);
            if (created.Problem.Length > 0 || created.Text != branch || created.Folder.Length == 0)
            {
                candidate.Message = created.Problem.Length > 0 ? created.Problem : $"Inspect {branch} before retrying. The host did not confirm creation.";
                return;
            }

            candidate.Folder = created.Folder;
        }
        catch (IOException exception)
        {
            candidate.Message = $"Inspect {branch} before retrying. {exception.Message}";
            return;
        }

        if (candidate.Profile is not { } leader || !IsCandidateReady(leader, origin.HostId))
        {
            candidate.Message = $"The selected profile changed. No task started. Worktree retained on {branch}.";
            return;
        }

        var project = new ProjectInfo(Guid.NewGuid(), candidate.Name, string.Empty, [new(origin.HostId, candidate.Folder)]);
        var request = new TaskRequest(id, prompt, [leader], [], string.Empty, string.Empty) { MasterHostId = FindLocalId(), Project = project, BranchSourceId = origin.TaskId };
        if (!host.Link.StartTask(request))
        {
            candidate.Message = $"The host disconnected. Worktree retained on {branch}.";
            return;
        }

        var summary = new RunSummary(id, true, Guid.Empty, 0, RunPhase.Queued, prompt) { Project = project, BranchSourceId = origin.TaskId, Leader = candidate.Name };
        var thread = Follow(summary, origin.HostId, null);
        thread.Origin = origin with { TargetFolder = candidate.Folder, Branch = branch, CandidateName = candidate.Name };
        thread.Leader = leader;
        candidate.Attach(thread);
        SaveConversations();
    }
}
