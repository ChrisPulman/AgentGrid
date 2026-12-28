// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Connectors;

namespace AgentGrid.App.ViewModels;

/// <summary>Holds an independently connected service for the lifetime of the review window.</summary>
internal sealed partial class ChannelConnection : ViewModel, IDisposable
{
    /// <summary>The connected Master.</summary>
    private readonly MainViewModel _main;

    /// <summary>The service implementation.</summary>
    private readonly IServiceChannel _channel;

    /// <summary>Persistent thread and delivery claims.</summary>
    private readonly ChannelLedger _ledger;

    /// <summary>Credentials pinned at connection time.</summary>
    private ChannelSource? _source;

    /// <summary>Cancellation for the current request.</summary>
    private CancellationTokenSource? _pending;

    /// <summary>Initializes a new instance of the <see cref="ChannelConnection"/> class.</summary>
    /// <param name="main">Connected Master.</param>
    /// <param name="kind">Provider.</param>
    /// <param name="channel">Provider adapter.</param>
    internal ChannelConnection(MainViewModel main, ChannelKind kind, IServiceChannel channel)
    {
        _main = main;
        _channel = channel;
        _ledger = main.OpenChannelLedger();
        Kind = kind;
        List<NodeViewModel> agents = [];
        foreach (var host in main.Hosts)
        {
            foreach (var agent in host.Nodes)
            {
                if (host.IsOnline && !agent.Agent.IsHosted && agent.Agent.IsUsable)
                {
                    agents.Add(agent);
                }
            }
        }

        Agents = [.. agents];
        Projects = Array.FindAll([.. main.Projects.Items], static project => !project.IsNone);
        Project = main.Projects.Selected.IsNone ? null : main.Projects.Selected;
    }

    /// <summary>Gets the service.</summary>
    public ChannelKind Kind { get; }

    /// <summary>Gets the required location format.</summary>
    public string TargetHint => Kind switch
    {
        ChannelKind.GitHub => "owner/repository#123",
        ChannelKind.Linear => "Issue UUID",
        ChannelKind.Google => "Spreadsheet ID",
        ChannelKind.Telegram => "Numeric chat ID",
        _ => "Channel ID",
    };

    /// <summary>Gets the allowed sender or Sheets column format.</summary>
    public string SenderHint => Kind switch
    {
        ChannelKind.Linear => "User UUID",
        ChannelKind.Google => "Column, e.g. Tasks!A:A",
        ChannelKind.Slack => "Slack member ID",
        _ => "Numeric user ID",
    };

    /// <summary>Gets the Google action warning or messaging policy.</summary>
    public string Notice => Kind == ChannelKind.Google
        ? "Rows have no verified author. Use a trusted sheet. Approved results append to the selected column."
        : "Only messages from the specified user are shown. Review the text before starting a task or replying.";

    /// <summary>Gets the review dialog.</summary>
    public ConfirmViewModel Confirm { get; } = new();

    /// <summary>Gets the installed local agents.</summary>
    public NodeViewModel[] Agents { get; }

    /// <summary>Gets available projects.</summary>
    public ProjectViewModel[] Projects { get; }

    /// <summary>Gets or sets the target.</summary>
    public string Target { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the sender.</summary>
    public string Sender { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the credential.</summary>
    public string Credential { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the reply.</summary>
    public string Reply { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets or sets the approved agent.</summary>
    public NodeViewModel? Agent { get; set => Set(ref field, value); }

    /// <summary>Gets or sets the selected project.</summary>
    public ProjectViewModel? Project { get; set => Set(ref field, value); }

    /// <summary>Gets whether a request is pending.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Gets whether credentials are pinned.</summary>
    public bool Connected { get; private set => Set(ref field, value); }

    /// <summary>Gets a status without exposing provider response bodies or request URLs.</summary>
    public string Status { get; private set => Set(ref field, value); } = "Disconnected";

    /// <summary>Gets matching messages.</summary>
    public ChannelPost[] Posts { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the post under review.</summary>
    public ChannelPost? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Reply = string.Empty;
            UpdateTask();
        }
    }

    /// <summary>Gets the associated conversation.</summary>
    public ThreadViewModel? Linked { get; private set => Set(ref field, value); }

    /// <summary>Gets whether a new task may be requested.</summary>
    public bool CanStart { get; private set => Set(ref field, value); }

    /// <inheritdoc/>
    public void Dispose()
    {
        Disconnect();
        _pending?.Dispose();
    }

    /// <summary>Clears the account and messages, invalidating pending approvals.</summary>
    internal void Disconnect()
    {
        _source = null;
        _pending?.Cancel();
        Confirm.Cancel();
        Connected = false;
        Selected = null;
        Posts = [];
        Credential = string.Empty;
        Reply = string.Empty;
        Status = "Disconnected";
    }

    /// <summary>Fetches only from the configured endpoint and pins the approved account.</summary>
    /// <returns>The refresh operation.</returns>
    internal async Task RefreshAsync()
    {
        if (Busy || Confirm.IsOpen)
        {
            return;
        }

        var source = _source ?? new ChannelSource(Kind, Target.Trim(), Sender.Trim(), Credential.Trim());
        if (!Valid(source.Target) || !Valid(source.Sender) || !Valid(source.Credential))
        {
            Status = "Enter a target, sender or range, and session credential.";
            return;
        }

        _source = source;
        Connected = true;
        Credential = string.Empty;
        await RequestAsync(source, null, string.Empty);
    }

    /// <summary>Validates one nonempty single-line account identifier.</summary>
    /// <param name="value">Input.</param>
    /// <returns>Whether the field can be used.</returns>
    private static bool Valid(string value) => !string.IsNullOrWhiteSpace(value) && value.AsSpan().IndexOfAny('\0', '\r', '\n') < 0;

    /// <summary>Filters repeated provider events and fails closed on identity drift.</summary>
    /// <param name="source">Pinned account.</param>
    /// <param name="posts">Provider messages.</param>
    /// <returns>Unique messages from the approved sender.</returns>
    private static ChannelPost[] Filter(ChannelSource source, ChannelPost[] posts)
    {
        HashSet<string> seen = [with(StringComparer.Ordinal)];
        List<ChannelPost> accepted = [];
        foreach (var post in posts)
        {
            if (post.Sender == source.Sender && Valid(post.ThreadId) && Valid(post.EventId)
                && !string.IsNullOrWhiteSpace(post.Text) && seen.Add(post.EventId))
            {
                accepted.Add(post);
            }
        }

        return [.. accepted];
    }
}
