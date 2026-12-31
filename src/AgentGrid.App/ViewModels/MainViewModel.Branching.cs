// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.ViewModels;

/// <summary>Starts independent experiments without continuing a provider session.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Describes files retained after a host disconnects.</summary>
    /// <param name="origin">The source and optional experimental folder.</param>
    /// <returns>The recovery message.</returns>
    private static string DescribeBranchDisconnect(ConversationBranch origin) => origin.TargetFolder.Length > 0
        ? $"The host disconnected. The worktree was kept at {origin.TargetFolder} on {origin.Branch}. Open its experiment project to retry or recover with Git."
        : "The host disconnected. The source was kept. Try again when it reconnects.";

    /// <summary>Overrides the model for this request without changing the account's saved defaults.</summary>
    /// <param name="profile">The current profile.</param>
    /// <param name="chosen">The selected node.</param>
    /// <param name="model">The requested model.</param>
    /// <returns>The one approved target, or no target when it is stale.</returns>
    private static NodeProfile[] ApplyBranchModel(NodeProfile profile, NodeViewModel chosen, Choice? model)
    {
        if (model is null || model.Value == profile.Model)
        {
            return [profile];
        }

        return Array.Exists(chosen.Models, item => item.Value == model.Value)
            ? [profile with { Model = model.Value, Effort = string.Empty, IsUltracode = false }]
            : [];
    }

    /// <summary>Creates and validates an isolated project before sending any task.</summary>
    /// <param name="project">The source project.</param>
    /// <param name="origin">The source link.</param>
    /// <param name="id">The independent task.</param>
    /// <param name="target">The requested folder.</param>
    /// <param name="host">The source host.</param>
    /// <returns>The prepared project or an error with no task started.</returns>
    private static async Task<(ProjectInfo? Project, ConversationBranch Origin, string Problem)> CreateBranchWorktreeAsync(
        ProjectInfo? project,
        ConversationBranch origin,
        Guid id,
        string target,
        HostViewModel host)
    {
        if (project is null)
        {
            return (null, origin, "This task has no project to branch.");
        }

        var name = $"{BranchWorktrees.Prefix}{id:N}";
        ProjectAnswer answer;
        try
        {
            answer = await HostCalls.RunProjectAsync(host.Link, new(ProjectAction.CreateWorktree, origin.SourceFolder) { Name = name, Target = target }, CancellationToken.None);
        }
        catch (IOException exception)
        {
            return (project, origin, $"Creation was not confirmed. Inspect {target} and {name} on {host.Name} before retrying. {exception.Message}");
        }

        if (answer.Problem.Length > 0)
        {
            return (project, origin, answer.Problem);
        }

        if (answer.Text != name || answer.Folder.Length == 0)
        {
            return (project, origin, "The host did not confirm a separate worktree. Update its AgentGrid version and try again.");
        }

        var experiment = new ProjectInfo(Guid.NewGuid(), $"{project.Name} experiment", string.Empty, [new(host.Saved.Id, answer.Folder)]);
        return (experiment, origin with { TargetFolder = answer.Folder, Branch = name }, string.Empty);
    }

    /// <summary>Connects branch controls after creation or restoration.</summary>
    /// <param name="thread">The conversation.</param>
    private void ConnectBranching(ThreadViewModel thread)
    {
        foreach (var lane in thread.Lanes)
        {
            lane.ControlChild = ControlChildAsync;
        }

        thread.Branching.Comparison.Owner = this;
        thread.Branching.ListDestinations = () => Array.FindAll([.. Orchestrators], node =>
            node.IsReady && (thread.Project is null || thread.Project.FindFolder(node.HostId).Length > 0));
        thread.Branching.Start = (turn, prompt, worktree, target) => StartBranchAsync(thread, turn, prompt, worktree, target);
        thread.Branching.Continue = (prompt, session) => ContinueOnProvider(thread, prompt, session);
        thread.Branching.Visit = () =>
        {
            if (thread.Origin is { } origin && _threads.TryGetValue(origin.TaskId, out var source))
            {
                Open(source);
            }
            else
            {
                Confirm.Tell("Source conversation unavailable", "It may have been deleted. The branch keeps its own conversation and files.");
            }
        };
        thread.Branching.Cleanup = () => CleanupBranchAsync(thread);
    }

    /// <summary>Continues a conversation on exactly the reviewed installation.</summary>
    /// <param name="source">The completed source conversation.</param>
    /// <param name="prompt">The explicit follow-up.</param>
    /// <param name="session">An eligible native session, if any.</param>
    /// <returns>A problem or an empty string on submission.</returns>
    private string ContinueOnProvider(ThreadViewModel source, string prompt, string session)
    {
        var place = FindPlace(source);
        if (place is null || IsSending || Selected != source || !_threads.ContainsKey(source.TaskId))
        {
            return "Reopen this conversation and check its project before switching providers.";
        }

        var line = ListBranchLeaders(place, source, false);
        if (line.Length != 1 || !source.Branching.HasDestination)
        {
            return DescribeUnavailable(place, source, false);
        }

        var host = FindHost(line[0].HostId)!;
        var request = CreateRequest(prompt, line, source, place, out var summary) with
        {
            SessionId = session,
            SharedMemory = source.Branching.SharedMemory,
            AllowCloudMemory = source.Branching.AllowCloudMemory,
            History = session.Length == 0 ? source.Branching.Preview : string.Empty,
        };
        if (!host.Link.StartTask(request))
        {
            return "The destination disconnected. The original conversation and follow-up were kept.";
        }

        _ = Follow(summary, host.Saved.Id, source);
        source.Leader = line[0];
        source.SharedMemory = request.SharedMemory;
        source.AllowCloudMemory = request.AllowCloudMemory;
        SaveConversations();
        return string.Empty;
    }

    /// <summary>Starts a new request with only the selected source context.</summary>
    /// <param name="source">The source conversation.</param>
    /// <param name="turn">The selected turn.</param>
    /// <param name="prompt">The new request.</param>
    /// <param name="worktree">Whether files must be isolated.</param>
    /// <param name="target">The new absolute folder on the leading host.</param>
    /// <returns>A failure description, or an empty string on success.</returns>
    private async Task<string> StartBranchAsync(ThreadViewModel source, BranchTurn turn, string prompt, bool worktree, string target)
    {
        var place = FindPlace(source);
        if (place is null || IsSending)
        {
            return "The source project is unavailable or another request is being sent. Try again when it is ready.";
        }

        var line = ListBranchLeaders(place, source, worktree);
        if (line.Length == 0)
        {
            return DescribeUnavailable(place, source, worktree);
        }

        // Capture before awaiting a host so later source turns cannot enter the branch.
        var history = source.Branching.Preview;
        var sharedMemory = source.Branching.SharedMemory;
        var allowCloudMemory = sharedMemory && source.Branching.AllowCloudMemory;
        var id = Guid.NewGuid();
        var project = source.Project;
        var origin = new ConversationBranch(turn.TaskId, source.Title, line[0].HostId, project?.FindFolder(line[0].HostId) ?? string.Empty, string.Empty, string.Empty) { History = history };
        var host = FindHost(line[0].HostId)!;
        IsSending = true;
        try
        {
            if (worktree)
            {
                var prepared = await CreateBranchWorktreeAsync(project, origin, id, target, host);
                if (prepared.Problem.Length > 0)
                {
                    return prepared.Problem;
                }

                (project, origin) = (prepared.Project, prepared.Origin);
                Projects.Open(project);
            }

            var request = new TaskRequest(id, prompt, line, ListWorkers(), string.Empty, history)
            {
                MasterHostId = FindLocalId(),
                Project = project,
                BranchSourceId = turn.TaskId,
                SharedMemory = sharedMemory,
                AllowCloudMemory = allowCloudMemory,
            };
            if (!host.Link.StartTask(request))
            {
                return DescribeBranchDisconnect(origin);
            }

            var summary = new RunSummary(id, true, Guid.Empty, 0, RunPhase.Queued, prompt) { Project = project, BranchSourceId = turn.TaskId, Leader = $"{line[0].Name} on {host.Name}" };
            var branch = Follow(summary, host.Saved.Id, null);
            branch.Origin = origin;
            branch.Leader = line[0];
            branch.SharedMemory = request.SharedMemory;
            branch.AllowCloudMemory = request.AllowCloudMemory;
            ConnectBranching(branch);
            SaveConversations();
            Open(branch);
            return string.Empty;
        }
        finally
        {
            IsSending = false;
        }
    }

    /// <summary>Explains why a selected provider cannot take the branch.</summary>
    /// <param name="place">The project.</param>
    /// <param name="source">The source task.</param>
    /// <param name="worktree">Whether the host must stay fixed.</param>
    /// <returns>Recovery guidance.</returns>
    private string DescribeUnavailable(ProjectViewModel place, ThreadViewModel source, bool worktree)
    {
        if (source.Branching.HasDestination)
        {
            return "The selected account or model is unavailable for this project. Reopen the form to refresh available choices.";
        }

        return worktree ? "No orchestrator on the source task's host is ready. The target folder belongs to that host." : _line.DescribeAbsence(place);
    }

    /// <summary>Limits experimental worktrees to the source host shown by the form.</summary>
    /// <param name="place">The source project.</param>
    /// <param name="source">The source conversation.</param>
    /// <param name="worktree">Whether the host must stay fixed.</param>
    /// <returns>The eligible orchestrators.</returns>
    private NodeProfile[] ListBranchLeaders(ProjectViewModel place, ThreadViewModel source, bool worktree)
    {
        var line = _line.List(place);
        if (source.Branching.Destination is { } chosen)
        {
            var profile = chosen.ToProfile();
            return !chosen.IsReady || (worktree && profile.HostId != source.Branching.TargetHostId) || !Array.Exists(line, item => item == profile)
                ? []
                : ApplyBranchModel(profile, chosen, source.Branching.SelectedModel);
        }

        if (!worktree)
        {
            return line;
        }

        foreach (var node in Orchestrators)
        {
            if (node.HostId == source.Branching.TargetHostId && node.IsReady)
            {
                return Array.FindAll(line, node => node.HostId == source.Branching.TargetHostId);
            }
        }

        return [];
    }

    /// <summary>Removes only a finished experiment's unchanged worktree.</summary>
    /// <param name="thread">The experimental task.</param>
    /// <returns>The cleanup result.</returns>
    private async Task<string> CleanupBranchAsync(ThreadViewModel thread)
    {
        var problem = DescribeCleanupDuty(thread);
        if (problem.Length > 0)
        {
            return problem;
        }

        if (thread.Origin is not { TargetFolder.Length: > 0 } origin || FindHost(origin.HostId) is not { IsOnline: true } host)
        {
            return "The worktree host is unavailable. Its files were kept.";
        }

        var answer = await HostCalls.RunProjectAsync(host.Link, new(ProjectAction.RemoveWorktree, origin.SourceFolder) { Name = origin.Branch, Target = origin.TargetFolder }, CancellationToken.None);
        if (answer.Problem.Length == 0 && answer.Text.StartsWith("Worktree removed.", StringComparison.Ordinal) && thread.Project is { } project)
        {
            Projects.Remove(project);
        }

        if (answer.Problem.Length > 0)
        {
            return answer.Problem;
        }

        return answer.Text.Length > 0 ? answer.Text : "The host did not confirm cleanup. Its files were kept.";
    }

    /// <summary>Checks whether a known task still needs the experimental folder.</summary>
    /// <param name="thread">The experiment.</param>
    /// <returns>The reason to keep it, or an empty string.</returns>
    private string DescribeCleanupDuty(ThreadViewModel thread)
    {
        if (thread.IsActive || thread.Queue.HasItems)
        {
            return "Stop the task and empty its queue before cleanup.";
        }

        return thread.Project is { } project && HasWorkspaceEdits(project.Id)
            ? "Save or revert the workspace edits before removing the worktree."
            : DescribeOtherUsers(thread);
    }

    /// <summary>Checks whether other tasks still need this worktree.</summary>
    /// <param name="thread">The experimental task.</param>
    /// <returns>The reason to keep the worktree, or an empty string.</returns>
    private string DescribeOtherUsers(ThreadViewModel thread)
    {
        foreach (var other in Threads)
        {
            if (other != thread && other.Project?.Id == thread.Project?.Id && (other.IsActive || other.Queue.HasItems))
            {
                return "Another task uses this experiment. Stop it and empty its queue before cleanup.";
            }
        }

        return string.Empty;
    }

    /// <summary>Contacts only the provider host named by the active child.</summary>
    /// <param name="task">Owning task.</param>
    /// <param name="child">Routing information.</param>
    /// <param name="stop">Whether to interrupt.</param>
    /// <param name="text">Message to send.</param>
    /// <returns>Failure explanation or empty on success.</returns>
    private async Task<string> ControlChildAsync(Guid task, NativeChildEvent child, bool stop, string text)
    {
        const int TimeoutSeconds = 15;
        if (FindHost(child.HostId) is not { IsOnline: true } host)
        {
            return "Reconnect the provider host to control this child.";
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(TimeoutSeconds));
            return await HostCalls.ControlChildAsync(host.Link, task, child, stop, text, timeout.Token);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or InvalidOperationException)
        {
            return "The host did not confirm this action.";
        }
    }
}
