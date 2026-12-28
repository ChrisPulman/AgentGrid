// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Manages the bot identities visible through one authenticated node connection.</summary>
internal sealed partial class BotManager : ViewModel
{
    /// <summary>The selected host connection.</summary>
    private readonly HostViewModel _host;

    /// <summary>Opens a retained worktree in its own project.</summary>
    private readonly Action<ProjectInfo> _open;

    /// <summary>Initializes a new instance of the <see cref="BotManager"/> class.</summary>
    /// <param name="main">The owning Master.</param>
    /// <param name="host">Execution node.</param>
    internal BotManager(MainViewModel main, HostViewModel host)
    {
        _host = host;
        _open = project =>
        {
            main.StartNew();
            main.Projects.Open(project);
        };
        List<ProjectViewModel> projects = [];
        foreach (var project in main.Projects.Items)
        {
            if (project.Info.FindFolder(host.Saved.Id).Length != 0)
            {
                projects.Add(project);
            }
        }

        Projects = [.. projects];
        Agents = Array.FindAll([.. host.Nodes], static item => !item.Agent.IsHosted && item.Agent.IsUsable);
        Project = projects.Contains(main.Projects.Selected) ? main.Projects.Selected : null;
    }

    /// <summary>Gets or sets the visible page.</summary>
    public int Page { get; set => Set(ref field, value); }

    /// <summary>Gets the target host.</summary>
    public string HostName => _host.Name;

    /// <summary>Gets the pairing fingerprint that can be approved on another Master.</summary>
    public string Caller { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the accessible identities.</summary>
    public BotCard[] Cards { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the bot under review.</summary>
    public BotCard? Selected
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(Owned));
            Raise(nameof(CanRun));
            Raise(nameof(CanStop));
            Raise(nameof(Access));
            Raise(nameof(ScheduleText));
        }
    }

    /// <summary>Gets whether the selected bot belongs to this Master.</summary>
    public bool Owned => Selected?.Definition is not null;

    /// <summary>Gets whether to offer invocation.</summary>
    public bool CanRun => Selected is { Revoked: false } card && !Array.Exists(card.Runs, static run => run.Active);

    /// <summary>Gets whether the automation can be stopped.</summary>
    public bool CanStop => Owned && Selected is { Revoked: false };

    /// <summary>Gets the visible caller scope.</summary>
    public string Access => Selected?.Definition is { } bot
        ? $"{bot.Agent.Name} · {bot.Agent.Permission} · {(bot.SharedMemory ? "Memory per run" : "Memory off")} · {bot.Callers.Length} additional callers"
        : "Invocation only. The owner manages this bot and its history.";

    /// <summary>Gets the current timer state.</summary>
    public string ScheduleText => Selected?.Definition?.Schedule switch
    {
        _ when Selected is { Revoked: true } => "Revoked · No future runs",
        { Problem.Length: > 0 } schedule => schedule.Problem,
        { Next: { } next } schedule => $"{schedule.Repeat} · Next run {next:u}",
        _ => "No pending schedule",
    };

    /// <summary>Gets the explicit approval dialog.</summary>
    public ConfirmViewModel Confirm { get; } = new();

    /// <summary>Gets the most recent operation result.</summary>
    public string Status { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether a node call is pending.</summary>
    public bool Busy { get; private set => Set(ref field, value); }

    /// <summary>Queries the original host.</summary>
    /// <returns>The current filtered bot list.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RefreshAsync() => ExecuteAsync(new(BotAction.List, Guid.Empty));

    /// <summary>Reviews invocation, human takeover or revocation.</summary>
    /// <param name="action">Operation to confirm.</param>
    internal void Ask(BotAction action)
    {
        if (Selected is not { } bot)
        {
            return;
        }

        var details = action switch
        {
            BotAction.Run => "Start the fixed task using this node's agent account. This may consume credits.",
            BotAction.TakeOver => "Retire this bot, cancel its current work and remove its schedule and caller grants. Open its retained checkout after cancellation to continue manually.",
            _ => "Remove caller grants and schedules and cancel active work. The history and worktrees remain available. This cannot be undone.",
        };
        var verb = action == BotAction.TakeOver ? "Take over" : action.ToString();
        Confirm.Ask($"{verb} {bot.Name}?", $"{HostName}\n{details}", verb, () => _ = ExecuteAsync(new(action, bot.Id)));
    }

    /// <summary>Opens an owner's retained checkout once the agent has finished.</summary>
    /// <param name="run">Historical run.</param>
    /// <returns>Whether the project opened.</returns>
    internal bool Open(BotRun run)
    {
        if (!Owned || run.Active || Selected is not { } card || !Array.Exists(card.Runs, item => item == run))
        {
            return false;
        }

        _open(new(run.TaskId, $"{card.Name} · {run.Started:u}", string.Empty, [new(_host.Saved.Id, run.Workspace)]));
        return true;
    }

    /// <summary>Executes one operation and replaces stale authority with the host reply.</summary>
    /// <param name="command">Reviewed request.</param>
    /// <returns>The server result.</returns>
    private async Task ExecuteAsync(BotCommand command)
    {
        if (Busy || Confirm.IsOpen)
        {
            return;
        }

        Busy = true;
        try
        {
            var previous = Selected?.Id;
            var reply = await HostCalls.BotsAsync(_host.Link, command, CancellationToken.None);
            Caller = reply.Caller;
            Cards = reply.Cards;
            Selected = command.Action == BotAction.Create ? Cards[^1] : Array.Find(Cards, item => item.Id == previous) ?? Array.Find(Cards, static _ => true);
            if (command.Action == BotAction.Create)
            {
                Clear();
                Page = 0;
            }

            Status = reply.Message;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Status = error.Message;
        }
        finally
        {
            Busy = false;
        }
    }
}
