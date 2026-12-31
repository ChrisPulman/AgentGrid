// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Connects reviewed external sessions to the existing paired host workflow.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>The lazily created import library.</summary>
    private SessionLibraryViewModel? _sessions;

    /// <summary>Gets preview, retention and search controls for external sessions.</summary>
    public SessionLibraryViewModel Sessions => _sessions ??= new(
        _settings.ImportedSessions,
        SessionAccounts,
        () => Projects.Selected.IsNone ? Guid.Empty : Projects.Selected.Info.Id,
        imports => Change(settings => settings with { ImportedSessions = imports }),
        TimeProvider.System,
        ResumeImportedAsync) { Projects = Projects };

    /// <summary>Ensures native resume preserves the imported workspace and selected project.</summary>
    /// <param name="session">The reviewed session.</param>
    /// <param name="project">The selected project.</param>
    /// <param name="runtime">The paired node's runtime identifier.</param>
    /// <returns>A recovery message or an empty value.</returns>
    private static string SessionProjectProblem(ImportedSession session, ProjectInfo? project, string runtime)
    {
        if (project is null || project.Id == Guid.Empty || project.Id != session.ProjectId || string.IsNullOrWhiteSpace(session.Folder))
        {
            return "Select the same project used for the import and a session containing its original workspace.";
        }

        return !SessionWorkspace.Matches(runtime, project.FindFolder(session.HostId), session.Folder)
            ? "The project's folder on the original host differs from this session's workspace. Review the project folder before resuming."
            : string.Empty;
    }

    /// <summary>Lists configured accounts without reading their private histories.</summary>
    /// <returns>The available node profiles.</returns>
    private NodeViewModel[] SessionAccounts()
    {
        var accounts = new List<NodeViewModel>();
        foreach (var host in Hosts)
        {
            foreach (var node in host.Nodes)
            {
                if (node.Agent.Kind is AgentKind.Claude or AgentKind.Codex)
                {
                    accounts.Add(node);
                }
            }
        }

        return [.. accounts];
    }

    /// <summary>Starts the native conversation on its original paired host and account.</summary>
    /// <param name="session">The reviewed import.</param>
    /// <param name="prompt">The explicit follow-up.</param>
    /// <returns>The result and guidance.</returns>
    private Task<string> ResumeImportedAsync(ImportedSession session, string prompt)
    {
        var key = $"{session.HostId:N}/{session.InstallationId}/{session.Kind}/{session.SessionId}";
        foreach (var threadInProgress in _threads.Values)
        {
            if (threadInProgress.IsActive && string.Equals(threadInProgress.ImportKey, key, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult("This imported session already has a running AgentGrid task. Follow that task before resuming again.");
            }
        }

        var host = FindHost(session.HostId);
        var node = FindSessionAccount(session);
        var project = Projects.Selected.IsNone ? null : Projects.Selected.Info;
        if (!session.HasNativeSession || host is not { IsOnline: true } || node is not { IsReady: true })
        {
            return Task.FromResult("Reconnect the original host and configured account before resuming this native session.");
        }

        var problem = SessionProjectProblem(session, project, host.Link.Platform);
        if (problem.Length > 0)
        {
            return Task.FromResult(problem);
        }

        var profile = node.ToProfile() with { WorkingDirectory = project!.FindFolder(session.HostId) };
        var summary = new RunSummary(Guid.NewGuid(), true, Guid.Empty, 0, RunPhase.Queued, prompt) { Project = project, Leader = $"{profile.Name} on {host.Name}" };
        var request = new TaskRequest(summary.RunId, prompt, [profile], [], session.SessionId, string.Empty) { MasterHostId = FindLocalId(), Project = project };
        if (!host.Link.StartTask(request))
        {
            return Task.FromResult("The original host disconnected before accepting the session. The follow-up is preserved.");
        }

        Sessions.ClearSubmittedDraft(session.Id, prompt);
        var thread = Follow(summary, host.Saved.Id, null);
        thread.Leader = profile;
        thread.ImportKey = key;
        Selected = thread;
        Settings.Close();
        SaveConversations();
        return Task.FromResult("The native session was sent to its original account. Follow the conversation for provider availability and any permission requests.");
    }

    /// <summary>Finds the exact provider account selected when importing.</summary>
    /// <param name="session">The import.</param>
    /// <returns>The configured account, or no match.</returns>
    private NodeViewModel? FindSessionAccount(ImportedSession session)
    {
        foreach (var node in SessionAccounts())
        {
            if (node.HostId == session.HostId && node.InstallationId == session.InstallationId && node.Agent.Kind == session.Kind)
            {
                return node;
            }
        }

        return null;
    }
}
