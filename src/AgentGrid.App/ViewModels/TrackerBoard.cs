// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.Services.Trackers;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>One explicit tracker connection and its planning surface.</summary>
internal sealed partial class TrackerBoard : ViewModel, IDisposable
{
    /// <summary>Master responsible for task launch.</summary>
    private readonly MainViewModel _main;

    /// <summary>Selected local project.</summary>
    private readonly ProjectInfo _project;

    /// <summary>Transport for this service.</summary>
    private readonly ITracker _tracker;

    /// <summary>Durable draft registry.</summary>
    private readonly TrackerStore _store;

    /// <summary>Clock for rate limits.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Window lifetime.</summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>Connected scope.</summary>
    private TrackerAccount? _account;

    /// <summary>Current remote page set.</summary>
    private TrackerItem[] _items = [];

    /// <summary>Last saved version.</summary>
    private TrackerNote _note = new(null, Guid.Empty, Guid.Empty);

    /// <summary>Original revision for this editor.</summary>
    private string _revision = string.Empty;

    /// <summary>Earliest permitted network retry.</summary>
    private DateTimeOffset _retry;

    /// <summary>Initializes a new instance of the <see cref="TrackerBoard"/> class.</summary>
    /// <param name="main">Master.</param>
    /// <param name="project">Project snapshot.</param>
    /// <param name="kind">Service.</param>
    /// <param name="tracker">Adapter.</param>
    /// <param name="clock">Optional test clock.</param>
    internal TrackerBoard(MainViewModel main, ProjectInfo project, TrackerKind kind, ITracker tracker, TimeProvider? clock = null)
    {
        _main = main;
        _project = project;
        _tracker = tracker;
        _clock = clock ?? TimeProvider.System;
        Kind = kind;
        _store = main.TrackerNotes(project);
        Trees = main.TrackerTrees(project);
        Agents = Array.FindAll([.. main.Orchestrators], node => node.IsReady && !node.Agent.IsHosted && project.FindFolder(node.HostId).Length > 0);
    }

    /// <summary>Gets the service.</summary>
    public TrackerKind Kind { get; }

    /// <summary>Gets the user-facing service name shown in the planning window.</summary>
    public string ServiceName => Kind switch
    {
        TrackerKind.JiraCloud => "Jira Cloud",
        TrackerKind.JiraServer => "Jira Server",
        _ => Kind.ToString(),
    };

    /// <summary>Gets the project caption.</summary>
    public string Project => _project.Name;

    /// <summary>Gets whether a Jira site is required.</summary>
    public bool Jira => Kind is TrackerKind.JiraCloud or TrackerKind.JiraServer;

    /// <summary>Gets whether Jira needs a login.</summary>
    public bool Cloud => Kind == TrackerKind.JiraCloud;

    /// <summary>Gets the scope example.</summary>
    public string Hint => Kind switch
    {
        TrackerKind.GitHub => "organization:owner/repo:123 or user:owner/repo:123",
        TrackerKind.Linear => "Linear team UUID",
        _ => "Project key",
    };

    /// <summary>Gets the confirmation overlay.</summary>
    public ConfirmViewModel Confirm { get; } = new();

    /// <summary>Gets whether an account is selected.</summary>
    public bool Connected => _account is not null;

    /// <summary>Gets the selected target.</summary>
    public string Scope => _account?.ToString() ?? string.Empty;

    /// <summary>Gets or sets the remote target.</summary>
    public string Target { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the credential before connection.</summary>
    public string Credential { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the site.</summary>
    public string Site { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the user.</summary>
    public string User { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the latest result.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Connect to load issues. Credentials stay in this window.";

    /// <summary>Gets whether a request is in progress.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets or sets whether the board is shown.</summary>
    public bool Board { get; set => Set(ref field, value); } = true;

    /// <summary>Gets the filtered issues.</summary>
    public TrackerItem[] Results { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets whether the current query has no matches.</summary>
    public bool Empty => Results.Length == 0;

    /// <summary>Gets the shared list and board rows.</summary>
    public TrackerCard[] Cards { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets the state columns.</summary>
    public TrackerColumn[] Columns { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the search text.</summary>
    public string Search
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Filter();
            }
        }
    } = string.Empty;

    /// <summary>Gets the selected issue.</summary>
    public TrackerItem? Selected { get; private set => Set(ref field, value); }

    /// <summary>Gets the editor heading.</summary>
    public string Heading => Selected?.Key ?? "New issue";

    /// <summary>Gets whether a real issue is selected.</summary>
    public bool Existing => Selected is not null;

    /// <summary>Gets or sets the proposed title.</summary>
    public string Title { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets the proposed body.</summary>
    public string Body { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the available local worktrees.</summary>
    public WorktreeEntry[] Trees { get; }

    /// <summary>Gets or sets the selected worktree.</summary>
    public WorktreeEntry? Tree { get; set => Set(ref field, value); }

    /// <summary>Gets the eligible launch profiles.</summary>
    public NodeViewModel[] Agents { get; }

    /// <summary>Gets or sets the selected profile.</summary>
    public NodeViewModel? Agent { get; set => Set(ref field, value); }

    /// <summary>Gets the last task link.</summary>
    public string Link { get; private set => Set(ref field, value); } = string.Empty;

    /// <inheritdoc/>
    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        Clear();
    }

    /// <summary>Removes account-bound data and any pending approval.</summary>
    internal void Clear()
    {
        Confirm.Cancel();
        _account = null;
        Credential = string.Empty;
        User = string.Empty;
        Site = string.Empty;
        Target = string.Empty;
        Agent = null;
        _retry = default;
        _items = [];
        Search = string.Empty;
        Filter();
        Select(null);
        Raise(nameof(Connected));
        Raise(nameof(Scope));
        Status = "Disconnected. Saved drafts stay in this Master profile.";
    }

    /// <summary>Searches the entire snapshot without switching accounts.</summary>
    /// <param name="query">User search.</param>
    /// <returns>Matching issues.</returns>
    internal TrackerItem[] Find(string query)
    {
        var term = query.Trim();
        return Array.FindAll(_items, item => Matches(item, term));
    }

    /// <summary>Checks all searchable fields.</summary>
    /// <param name="item">Issue.</param>
    /// <param name="query">Local query.</param>
    /// <returns>Whether the issue matches.</returns>
    private static bool Matches(TrackerItem item, string query) =>
        item.Key.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
        || item.Body.Contains(query, StringComparison.OrdinalIgnoreCase) || item.Status.Contains(query, StringComparison.OrdinalIgnoreCase);

    /// <summary>Filters the snapshot without making another API call.</summary>
    private void Filter()
    {
        Results = Find(Search);
        Raise(nameof(Empty));
        Cards = Array.ConvertAll(Results, issue => new TrackerCard(issue) { Active = issue == Selected });
        Dictionary<string, List<TrackerCard>> groups = [with(StringComparer.Ordinal)];
        foreach (var card in Cards)
        {
            var state = string.IsNullOrWhiteSpace(card.Item.Status) ? "Unassigned" : card.Item.Status;
            ref var list = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(groups, state, out _);
            (list ??= []).Add(card);
        }

        List<TrackerColumn> columns = [];
        foreach (var (state, items) in groups)
        {
            columns.Add(new(state, [.. items]));
        }

        Columns = [.. columns];
    }
}
