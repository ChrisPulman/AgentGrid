// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Combines available resources and project-relative files for quick open.</summary>
internal sealed partial class WorkspaceBoard
{
    /// <summary>The in-flight file enumeration.</summary>
    private CancellationTokenSource? _search;

    /// <summary>Gets the matching items.</summary>
    public WorkspaceMatch[] Results { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets a value indicating whether quick open is active.</summary>
    public bool Searching
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(GroupsVisible));
            }
        }
    }

    /// <summary>Updates the quick-open list without allowing old file scans to replace newer results.</summary>
    /// <param name="text">A partial file path, tab name, URL or project name.</param>
    /// <returns>The file scan.</returns>
    internal async Task SearchAsync(string text)
    {
        Exploring = false;
        Activate(Active);
        if (_search is { } previous)
        {
            _ = previous.CancelAsync();
        }

        using var search = new CancellationTokenSource();
        _search = search;
        Searching = true;
        var query = text.Trim();
        var matches = Immediate(query);
        Results = [.. matches];
        try
        {
            if (_root is null)
            {
                return;
            }

            var files = await WorkspaceFiles.SearchAsync(_root, query, search.Token);
            search.Token.ThrowIfCancellationRequested();
            foreach (var path in files)
            {
                var tab = new WorkspaceTab("file", path);
                if (WorkspaceLayoutStore.ValidTab(tab))
                {
                    matches.Add(new("File", path, Tab: tab));
                }
            }

            Results = [.. matches];
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested)
        {
            // A newer query owns the results.
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Warning = "Local files are unavailable. Check the project's folder and permissions.";
        }
        finally
        {
            if (_search == search)
            {
                _search = null;
            }
        }
    }

    /// <summary>Returns to the currently active group.</summary>
    internal void StopSearch()
    {
        _search?.Cancel();
        Searching = false;
        Results = [];
    }

    /// <summary>Opens a result or activates an existing tab.</summary>
    /// <param name="match">The selected result.</param>
    /// <returns>The resource load.</returns>
    internal async Task ChooseAsync(WorkspaceMatch match)
    {
        StopSearch();
        if (match.Project is { } project)
        {
            _main.Projects.Selected = project;
        }
        else if (match.Page is { } page)
        {
            Activate(Left.Pages.Contains(page) ? Left : Right);
            Active.Selected = page;
        }
        else if (match.Tab is { Kind: "file" } file)
        {
            await OpenFileAsync(file.Target);
        }
        else if (match.Tab is { } tab)
        {
            await AddAsync(tab);
        }
    }

    /// <summary>Searches existing tabs, addresses and project names before disk results arrive.</summary>
    /// <param name="query">The current search.</param>
    /// <returns>The immediate results.</returns>
    private List<WorkspaceMatch> Immediate(string query)
    {
        var results = new List<WorkspaceMatch>();
        var url = new WorkspaceTab("url", query);
        if (WorkspaceLayoutStore.ValidTab(url))
        {
            results.Add(new("URL", query, Tab: url));
        }

        foreach (var group in new[] { Left, Right })
        {
            foreach (var page in group.Pages)
            {
                if (page.Label.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(new(page.Reference.Kind == "url" ? "URL tab" : "Tab", page.Label, Page: page));
                }
            }
        }

        foreach (var project in _main.Projects.Items)
        {
            if (!project.IsNone && project.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new("Workspace", project.Name, Project: project));
            }
        }

        return results;
    }
}
