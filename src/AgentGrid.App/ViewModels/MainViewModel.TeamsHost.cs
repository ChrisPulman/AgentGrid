// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Teams;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.App.ViewModels;

/// <summary>Routes authenticated Teams requests through the existing Master task operations.</summary>
internal sealed partial class MainViewModel : ITeamsHost
{
    /// <summary>The maximum remote request length.</summary>
    private const int TeamsMessageLength = 16_000;

    /// <summary>The maximum complete permission description.</summary>
    private const int TeamsPermissionLength = 2000;

    /// <summary>The maximum answer snapshot length.</summary>
    private const int TeamsAnswerLength = 12_000;

    /// <summary>The maximum worker label length.</summary>
    private const int TeamsLabelLength = 160;

    /// <inheritdoc/>
    TeamsProject[] ITeamsHost.Projects()
    {
        var projects = new List<TeamsProject>();
        foreach (var item in Projects.Items)
        {
            if (!item.IsNone)
            {
                projects.Add(new(item.Info.Id, TeamsSafeSnapshot(item.Info.Name, TeamsLabelLength)));
            }
        }

        return [.. projects];
    }

    /// <inheritdoc/>
    Guid ITeamsHost.Start(Guid project, string prompt, bool memory, Guid previous)
    {
        var place = Projects.Find(project);
        if (project == Guid.Empty || place.Info.Id != project || !TeamsTextValid(prompt))
        {
            throw new InvalidOperationException("Choose an available project and provide a bounded task without secrets.");
        }

        var continued = TeamsContinuation(previous, project);
        var line = _line.List(place);
        if (continued is not null)
        {
            line = _line.Keep(line, continued);
        }

        if (line.Length == 0 || FindHost(line[0].HostId) is not { IsOnline: true })
        {
            throw new InvalidOperationException("No orchestrator is ready for this project.");
        }

        var task = new QueuedTask(Guid.Empty, prompt) { Budget = Composer.Budget.Read(), SharedMemory = memory, AllowCloudMemory = false };
        return Start(task, line, continued, place)?.TaskId ?? throw new InvalidOperationException("The orchestrator could not accept the task.");
    }

    /// <inheritdoc/>
    TeamsProgress? ITeamsHost.Inspect(Guid task)
    {
        if (!_threads.TryGetValue(task, out var thread) || thread.TaskId != task || !Threads.Contains(thread))
        {
            return null;
        }

        var approval = FirstMobileApproval(thread);
        var (ticket, detail) = TeamsQuestion(approval);
        var workers = new List<TeamsWorker>();
        foreach (var worker in thread.Lanes)
        {
            if (thread.IsCurrentWorker(worker))
            {
                workers.Add(new(worker.Key.Lane, TeamsSafeSnapshot($"{worker.Badge} · {worker.Title}", TeamsLabelLength)));
            }
        }

        var status = approval is null ? thread.Main.Phase.ToString() : "Needs you";
        var answer = TeamsFinalAnswer(thread.Main);
        return new(status, !thread.IsActive, answer, [.. workers], ticket, detail);
    }

    /// <inheritdoc/>
    bool ITeamsHost.Steer(Guid task, int lane, string message)
    {
        var thread = TeamsThread(task);
        if (!thread.IsActive || !TeamsTextValid(message) || FindHost(thread.HostId) is not { IsOnline: true } host)
        {
            return false;
        }

        if (lane != 0)
        {
            var worker = TeamsWorker(thread, lane);
            if (worker is null)
            {
                return false;
            }

            message = TeamsWorkerMessage(worker, message);
        }

        if (!TeamsTextValid(message))
        {
            return false;
        }

        // The orchestrator remains the recipient; desktop lane selection and answer drafts are untouched.
        host.Link.Tell(thread.TaskId, message, []);
        return true;
    }

    /// <inheritdoc/>
    bool ITeamsHost.Decide(Guid task, string approvalId, bool allow)
    {
        var thread = TeamsThread(task);
        var approval = FirstMobileApproval(thread);
        if (!thread.IsActive || FindHost(thread.HostId) is not { IsOnline: true } host || approval is null
            || TeamsApprovalId(approval) != approvalId || !TeamsPermissionSafe(approval))
        {
            return false;
        }

        host.Link.ResolveApproval(approval.Lane.Key.RunId, approval.Number, new(allow, []));
        approval.IsSent = true;
        return true;
    }

    /// <summary>Formats worker context without changing the desktop selection.</summary>
    /// <param name="worker">The current assignment.</param>
    /// <param name="message">The supplied steering message.</param>
    /// <returns>Context addressed to the orchestrator.</returns>
    internal static string TeamsWorkerMessage(LaneViewModel worker, string message) =>
        $"[AgentGrid worker context · {$"{worker.Assignment} · {worker.Title}".ReplaceLineEndings(" ")}]\n{message}";

    /// <summary>Identifies the exact current approval independently of local answer drafts.</summary>
    /// <param name="approval">The current permission request.</param>
    /// <returns>The opaque question identity.</returns>
    internal static string TeamsApprovalId(ApprovalViewModel approval) => $"{approval.Lane.Key.RunId:N}/{approval.Lane.Key.Lane}/{approval.Number}";

    /// <summary>Rejects actions that cannot safely be displayed completely.</summary>
    /// <param name="approval">The request.</param>
    /// <returns>Whether remote allow or deny is supported.</returns>
    internal static bool TeamsPermissionSafe(ApprovalViewModel approval)
    {
        var detail = TeamsPermissionDetail(approval);
        return detail.Length <= TeamsPermissionLength && !DraftSecrets.Contains(detail) && Array.TrueForAll(approval.Questions, static question => question.IsPermission);
    }

    /// <summary>Offers only fully disclosed permission requests for remote decisions.</summary>
    /// <param name="approval">Current request, if any.</param>
    /// <returns>Approval identity and display text.</returns>
    private static (string Ticket, string Detail) TeamsQuestion(ApprovalViewModel? approval)
    {
        if (approval is null)
        {
            return (string.Empty, string.Empty);
        }

        return TeamsPermissionSafe(approval) ? (TeamsApprovalId(approval), TeamsPermissionDetail(approval)) : (string.Empty, "Review in AgentGrid");
    }

    /// <summary>Exclude tool notes, questions and previous turns from result delivery.</summary>
    /// <param name="lane">Orchestrator transcript.</param>
    /// <returns>The last answer in this turn.</returns>
    private static string TeamsFinalAnswer(LaneViewModel lane)
    {
        if (lane.Phase != RunPhase.Completed)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        foreach (var item in lane.Items)
        {
            if (item.Kind == ItemKind.Answer)
            {
                parts.Add(item.Text);
            }
            else if (item.IsRequest || item.IsQuiet)
            {
                parts.Clear();
            }
        }

        return TeamsSafeSnapshot(string.Join("\n\n", parts), TeamsAnswerLength);
    }

    /// <summary>Bounds text before transport and rejects known credential patterns.</summary>
    /// <param name="text">The supplied text.</param>
    /// <returns>Whether the request is valid.</returns>
    private static bool TeamsTextValid(string text) => !string.IsNullOrWhiteSpace(text) && text.Length <= TeamsMessageLength && !DraftSecrets.Contains(text);

    /// <summary>Bounds a remote snapshot.</summary>
    /// <param name="text">Snapshot text.</param>
    /// <param name="length">Maximum character count.</param>
    /// <returns>The bounded snapshot.</returns>
    private static string TeamsSafeSnapshot(string text, int length) => DraftSecrets.Contains(text) ? "Content requires review in AgentGrid." : text[..Math.Min(text.Length, length)];

    /// <summary>Reads the complete action without truncating its meaning.</summary>
    /// <param name="approval">The permission request.</param>
    /// <returns>The full description.</returns>
    private static string TeamsPermissionDetail(ApprovalViewModel approval) => $"{approval.Title}\n{approval.Detail}";

    /// <summary>Finds only a live worker in the current turn.</summary>
    /// <param name="thread">The current conversation.</param>
    /// <param name="lane">The worker number.</param>
    /// <returns>The current worker.</returns>
    private static LaneViewModel? TeamsWorker(ThreadViewModel thread, int lane)
    {
        foreach (var worker in thread.Lanes)
        {
            if (worker.Key.Lane == lane && thread.IsCurrentWorker(worker))
            {
                return worker;
            }
        }

        return null;
    }

    /// <summary>Validates an explicit continuation without queueing active work.</summary>
    /// <param name="previous">The previous task identifier.</param>
    /// <param name="project">The required project.</param>
    /// <returns>The ended conversation or null.</returns>
    /// <exception cref="InvalidOperationException">The previous turn is unavailable or active.</exception>
    private ThreadViewModel? TeamsContinuation(Guid previous, Guid project)
    {
        if (previous == Guid.Empty)
        {
            return null;
        }

        var thread = TeamsThread(previous);
        if (thread.IsActive || thread.Project?.Id != project)
        {
            throw new InvalidOperationException("Only an ended task in the same project can be continued.");
        }

        return thread;
    }

    /// <summary>Requires the exact retained current turn.</summary>
    /// <param name="task">The current turn identifier.</param>
    /// <returns>The retained current conversation.</returns>
    /// <exception cref="InvalidOperationException">The turn is unavailable.</exception>
    private ThreadViewModel TeamsThread(Guid task) =>
        _threads.TryGetValue(task, out var thread) && thread.TaskId == task && Threads.Contains(thread)
            ? thread
            : throw new InvalidOperationException("Task unavailable. Refresh its status.");
}
