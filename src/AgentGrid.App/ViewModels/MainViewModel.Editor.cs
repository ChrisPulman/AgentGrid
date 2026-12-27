// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Engine.Projects;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Adapts reviewed local editor snapshots to the normal task and approval flow.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>The optional native editor endpoint.</summary>
    private EditorBridge? _editorBridge;

    /// <summary>Starts the bridge only from configuration consumed at the desktop entry point.</summary>
    /// <param name="settings">The opt-in configuration, or no enabled bridge.</param>
    internal void StartEditorBridge(EditorBridgeSettings? settings)
    {
        if (settings is null)
        {
            return;
        }

        try
        {
            _editorBridge = new(
                settings.Port,
                settings.Token,
                async () => await Dispatcher.UIThread.InvokeAsync(EditorCatalog),
                async context => await Dispatcher.UIThread.InvokeAsync(() => SendEditorAsync(context)),
                async task => await Dispatcher.UIThread.InvokeAsync(() => EditorProgressAsync(task)));
        }
        catch (Exception exception) when (exception is System.Net.HttpListenerException or ArgumentException or InvalidOperationException)
        {
            Error = $"The editor bridge could not start. {exception.Message}";
        }
    }

    /// <summary>Lists projects whose source folder belongs to this computer.</summary>
    /// <returns>The explicitly selectable mappings and their tasks.</returns>
    internal EditorCatalog EditorCatalog()
    {
        var projects = new List<EditorProject>();
        var tasks = new List<EditorTask>();
        foreach (var host in Hosts)
        {
            if (!host.IsLocal)
            {
                continue;
            }

            foreach (var project in Projects.Items)
            {
                var folder = project.Info.FindFolder(host.Saved.Id);
                if (!project.IsNone && folder.Length > 0)
                {
                    projects.Add(new(project.Info.Id, host.Saved.Id, project.Name, folder));
                }
            }
        }

        foreach (var thread in Threads)
        {
            if (projects.Exists(project => project.ProjectId == thread.Project?.Id))
            {
                tasks.Add(new(thread.TaskId, thread.Project!.Id, thread.Title));
            }
        }

        return new([.. projects], [.. tasks]);
    }

    /// <summary>Sends an editor snapshot through the existing task and approval flow.</summary>
    /// <param name="context">The reviewed snapshot.</param>
    /// <returns>The accepted task.</returns>
    /// <exception cref="InvalidOperationException">The snapshot no longer matches or could not be sent.</exception>
    internal async Task<Guid> SendEditorAsync(EditorContext context)
    {
        context.Validate();
        CheckEditorDraft();
        var matched = MatchEditorProject(context);
        var existing = FindEditorTask(context.TaskId, matched.ProjectId);
        _ = await ReferenceFiles.ReadAsync(matched.Root, context.Path, CancellationToken.None);
        CheckEditorDraft();
        _ = MatchEditorProject(context);
        Projects.Selected = Projects.Find(matched.ProjectId);
        Selected = existing;
        Composer.Prompt = context.Preview();
        await SendAsync();
        if (Error.Length > 0 || Selected is null)
        {
            throw new InvalidOperationException(Error.Length > 0 ? Error : "The task was not accepted. Inspect the AgentGrid draft before retrying.");
        }

        return Selected.TaskId;
    }

    /// <summary>Reads progress without changing task selection.</summary>
    /// <param name="taskId">The task.</param>
    /// <returns>A progress frame.</returns>
    /// <exception cref="InvalidOperationException">The task or mapping has gone away.</exception>
    internal async Task<EditorProgress> EditorProgressAsync(Guid taskId)
    {
        ThreadViewModel? found = null;
        foreach (var thread in Threads)
        {
            foreach (var id in thread.TaskIds)
            {
                if (id != taskId)
                {
                    continue;
                }

                found = thread;
            }
        }

        var known = found ?? throw new InvalidOperationException("The task is no longer available.");
        var project = Array.Find(EditorCatalog().Projects, project => project.ProjectId == known.Project?.Id)
            ?? throw new InvalidOperationException("This task no longer has a local project mapping.");
        var state = await new ProjectService(() => project.Root).RunAsync(new(Core.Contracts.ProjectAction.Read, project.Root), Core.Contracts.PermissionLevel.ReadOnly, CancellationToken.None);
        var locations = new List<EditorLocation>();
        foreach (var file in state.State?.Files ?? [])
        {
            if (await ReadEditorLocationAsync(project.Root, file.Path) is { } location)
            {
                locations.Add(location);
            }
        }

        return new(known.TaskId, known.StateText, known.IsActive, [.. locations]);
    }

    /// <summary>Reads a safe current working-tree location without following ignored or linked paths.</summary>
    /// <param name="root">The local root.</param>
    /// <param name="path">The relative file.</param>
    /// <returns>A location or no navigable file.</returns>
    private static async Task<EditorLocation?> ReadEditorLocationAsync(string root, string path)
    {
        try
        {
            _ = await ReferenceFiles.ReadAsync(root, path, CancellationToken.None);
            var diff = await Git.ReadAsync(root, ["diff", "--no-ext-diff", "--no-color", "--unified=0", "HEAD", "--", $":(literal){path}"], CancellationToken.None);
            return new(path, FirstChangedLine(diff));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Finds the first changed line, with the file start as a fallback for new files.</summary>
    /// <param name="diff">A zero-context Git patch.</param>
    /// <returns>The one-based line.</returns>
    private static int FirstChangedLine(string diff)
    {
        foreach (var row in diff.Split('\n'))
        {
            if (!row.StartsWith("@@ ", StringComparison.Ordinal))
            {
                continue;
            }

            var plus = row.IndexOf('+');
            if (plus < 0)
            {
                continue;
            }

            var number = row[(plus + 1)..].Split([',', ' '])[0];
            return int.TryParse(number, out var line) ? Math.Max(1, line) : 1;
        }

        return 1;
    }

    /// <summary>Requires the existing composer to be idle.</summary>
    /// <exception cref="InvalidOperationException">A draft is already being composed.</exception>
    private void CheckEditorDraft()
    {
        if (Composer.HasDraft || IsSending)
        {
            throw new InvalidOperationException("Send or clear the AgentGrid draft before sending editor context.");
        }
    }

    /// <summary>Matches all three project identity fields.</summary>
    /// <param name="context">The source.</param>
    /// <returns>The exact mapping.</returns>
    /// <exception cref="InvalidOperationException">No mapping matches.</exception>
    private EditorProject MatchEditorProject(EditorContext context)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(context.Root));
        return Array.Find(EditorCatalog().Projects, project => project.ProjectId == context.ProjectId && project.HostId == context.HostId
            && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(project.Root)), root, comparison))
            ?? throw new InvalidOperationException("The project, host and local folder do not match. Refresh editor projects.");
    }

    /// <summary>Finds an existing task only inside the matched project.</summary>
    /// <param name="taskId">The requested task or an empty identifier.</param>
    /// <param name="projectId">The matched project.</param>
    /// <returns>The existing task or no task for a new conversation.</returns>
    /// <exception cref="InvalidOperationException">The task does not match.</exception>
    private ThreadViewModel? FindEditorTask(Guid taskId, Guid projectId)
    {
        if (taskId == Guid.Empty)
        {
            return null;
        }

        foreach (var thread in Threads)
        {
            if (thread.TaskId == taskId && thread.Project?.Id == projectId)
            {
                return thread;
            }
        }

        throw new InvalidOperationException("The target task does not belong to this project.");
    }
}
