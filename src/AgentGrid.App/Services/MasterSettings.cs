// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services;

/// <summary>Holds everything the master remembers.</summary>
internal sealed record MasterSettings
{
    /// <summary>Gets the secret from which hosts get their secrets for each other.</summary>
    public string Seed { get; init; } = Secrets.CreateToken();

    /// <summary>Gets the independently validated keyboard and accessibility preferences.</summary>
    public System.Text.Json.JsonElement? Desktop { get; init; }

    /// <summary>Gets named account choices without credentials or live session identifiers.</summary>
    public Accounts.AccountPreset[] AccountPresets { get; init; } = [];

    /// <summary>Gets reviewed model destinations by drafting purpose. No input or generated content is persisted here.</summary>
    public Dictionary<string, Generation.GenerationTarget> Generators { get; init; } = [];

    /// <summary>Gets the theme.</summary>
    public ThemeChoice Theme { get; init; }

    /// <summary>Gets a value indicating whether the hosts get the version of this program when theirs is older.</summary>
    public bool UpdatesHosts { get; init; } = true;

    /// <summary>Gets a value indicating whether release checks include preview builds.</summary>
    public bool PreviewReleases { get; init; }

    /// <summary>Gets the paired hosts.</summary>
    public SavedHost[] Hosts { get; init; } = [];

    /// <summary>Gets how the grid uses each node.</summary>
    public NodeSetup[] Nodes { get; init; } = [];

    /// <summary>Gets the projects.</summary>
    public ProjectInfo[] Projects { get; init; } = [];

    /// <summary>Gets the project that is open.</summary>
    public Guid ProjectId { get; init; }

    /// <summary>Gets how the user hears that the grid needs them.</summary>
    public NoticeSettings Notices { get; init; } = new();

    /// <summary>Gets the projects that hide provider-native subagent activity on this Master.</summary>
    public Guid[] HiddenSubagentProjects { get; init; } = [];

    /// <summary>Gets the workspaces with routine task notifications muted.</summary>
    public Guid[] MutedWorkspaces { get; init; } = [];

    /// <summary>Gets a value indicating whether to look for new versions of this program.</summary>
    public bool FindsUpdates { get; init; } = true;

    /// <summary>Gets a value indicating whether the program goes on when the user closes its window.</summary>
    public bool StaysOpen { get; init; } = true;

    /// <summary>Gets a value indicating whether Enter queues a prompt while a task runs.</summary>
    public bool QueuesByDefault { get; init; }

    /// <summary>Gets a value indicating whether the user has been told that the program goes on without its window.</summary>
    public bool KnowsTray { get; init; }

    /// <summary>Gets the tasks that start at set times.</summary>
    public ScheduledTask[] Schedule { get; init; } = [];

    /// <summary>Gets the tasks that wait for the end of others.</summary>
    public QueuedTask[] Queue { get; init; } = [];

    /// <summary>Gets the names that the user gave to tasks.</summary>
    public TaskTitle[] Titles { get; init; } = [];

    /// <summary>Gets the tasks that the user has deleted.</summary>
    public Guid[] Deleted { get; init; } = [];

    /// <summary>Gets conversations retained locally, including every request and lane.</summary>
    public SavedConversation[] Conversations { get; init; } = [];

    /// <summary>Gets explicitly retained external provider sessions.</summary>
    public ImportedSession[] ImportedSessions { get; init; } = [];

    /// <summary>Gets a value indicating whether the panel with the tasks stays open.</summary>
    public bool IsPanelPinned { get; init; } = true;

    /// <summary>Gets a value indicating whether the details panel stays open.</summary>
    public bool IsRightPanelPinned { get; init; } = true;

    /// <summary>Gets the preferred task panel width.</summary>
    public double PanelWidth { get; init; } = 260;

    /// <summary>Gets the preferred details panel width.</summary>
    public double RightPanelWidth { get; init; } = 350;

    /// <summary>Gets how the prompt is checked for spelling.</summary>
    public SpellingSettings Spelling { get; init; } = new();
}
