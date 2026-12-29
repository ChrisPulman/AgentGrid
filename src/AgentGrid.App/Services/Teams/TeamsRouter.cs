// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Teams;

namespace AgentGrid.App.Services.Teams;

/// <summary>Authorizes each message against this connection's immutable project grants.</summary>
/// <param name="host">Master operations.</param>
/// <param name="tenant">Authorized Entra tenant.</param>
/// <param name="grants">Permissions issued by the operator.</param>
internal sealed class TeamsRouter(ITeamsHost host, Guid tenant, TeamsGrant[] grants)
{
    /// <summary>Maximum number of simultaneous bindings per Master.</summary>
    private const int Capacity = 256;

    /// <summary>Maximum command history per connection.</summary>
    private const int History = 4096;

    /// <summary>Bound the response to fit a Teams activity.</summary>
    private const int Limit = 6_000;

    /// <summary>Guidance before a task starts.</summary>
    private const string SelectProject = "Send projects, then use <project name or ID>.";

    /// <summary>Activity IDs cannot repeat in the same conversation.</summary>
    private readonly HashSet<(string Conversation, string Id)> _seen = [];

    /// <summary>Retain a rolling window so busy connections continue to accept new commands.</summary>
    private readonly Queue<(string Conversation, string Id)> _order = new();

    /// <summary>Separate users in a shared channel never acquire each other's bindings.</summary>
    private readonly Dictionary<(Guid User, string Conversation, string Thread, bool Channel), Chat> _chats = [];

    /// <summary>Checks the sender, delivery and project before any action.</summary>
    /// <param name="delivery">Relay delivery.</param>
    /// <returns>Reply or silence for unauthorized and duplicate messages.</returns>
    internal TeamsReply? Receive(TeamsDelivery delivery)
    {
        var message = delivery.Message;
        if (!Valid(message) || delivery.Route == Guid.Empty || !Array.Exists(grants, grant => Permits(grant, message)))
        {
            return null;
        }

        if (!_seen.Add((message.Conversation, message.Id)))
        {
            return null;
        }

        _order.Enqueue((message.Conversation, message.Id));
        if (_order.Count > History)
        {
            _ = _seen.Remove(_order.Dequeue());
        }

        try
        {
            return Dispatch(message, delivery.Route);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or OperationCanceledException)
        {
            return new("The Master could not confirm this request. Check the task in AgentGrid before retrying.");
        }
    }

    /// <summary>Publishes changed states and single-use permission cards for the original sender.</summary>
    /// <returns>Updates addressed only to existing conversation routes.</returns>
    internal TeamsOutbound[] Updates()
    {
        var updates = new List<TeamsOutbound>();
        foreach (var chat in _chats.Values)
        {
            if (chat.Task == Guid.Empty || chat.Finished || !Available(chat))
            {
                continue;
            }

            if (host.Inspect(chat.Task) is { } current && chat.Changed(current))
            {
                updates.Add(new(chat.Route, Describe(chat, current)));
            }
        }

        return [.. updates];
    }

    /// <summary>Checks sender and channel scope.</summary>
    /// <param name="grant">Approved permission.</param>
    /// <param name="message">Inbound message.</param>
    /// <returns>Whether this grant applies.</returns>
    private static bool Permits(TeamsGrant grant, TeamsInbound message) => grant.User == message.User && (!message.Channel || grant.Channels);

    /// <summary>Matches a project unambiguously.</summary>
    /// <param name="allowed">Visible projects.</param>
    /// <param name="name">Requested name or identifier.</param>
    /// <returns>A single match.</returns>
    private static TeamsProject? Choose(TeamsProject[] allowed, string name)
    {
        if (Guid.TryParse(name, out var id))
        {
            return Array.Find(allowed, project => project.Id == id);
        }

        var matches = Array.FindAll(allowed, project => project.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return matches.Length == 1 ? matches[0] : null;
    }

    /// <summary>Lists active lanes.</summary>
    /// <param name="current">Task state.</param>
    /// <returns>Assignment labels and routing numbers.</returns>
    private static TeamsReply Workers(TeamsProgress? current) =>
        current is { Finished: false, Workers.Length: > 0 }
            ? new(Bound(string.Join("\n", Array.ConvertAll(current.Workers, static worker => $"{worker.Lane} · {worker.Label}"))))
            : new("No active workers.");

    /// <summary>Produces a scoped progress message.</summary>
    /// <param name="chat">Thread binding.</param>
    /// <param name="progress">Latest task progress.</param>
    /// <returns>Visible fields only.</returns>
    private static TeamsReply Describe(Chat chat, TeamsProgress progress)
    {
        if (progress.Finished)
        {
            return new(chat.Grant.Results && progress.Answer.Length > 0 ? Bound($"{progress.Status}\n{progress.Answer}") : progress.Status);
        }

        if (chat.Grant.Approve && progress.ApprovalId.Length > 0)
        {
            if (chat.Question != progress.ApprovalId)
            {
                chat.Question = progress.ApprovalId;
                chat.Ticket = Guid.NewGuid().ToString("N");
            }

            if (chat.Ticket.Length > 0)
            {
                return new(progress.Status, chat.Ticket, progress.ApprovalDetail);
            }
        }

        if (progress.ApprovalDetail.Length > 0)
        {
            return new($"{progress.Status} · Review in AgentGrid");
        }

        return new(progress.Workers.Length == 0 ? progress.Status : $"{progress.Status} · Workers {progress.Workers.Length}");
    }

    /// <summary>Splits off the first command word.</summary>
    /// <param name="text">Message.</param>
    /// <returns>Command and remainder.</returns>
    private static (string Verb, string Arguments) Split(string text)
    {
        const int pair = 2;
        var parts = text.Split((char[]?)null, pair, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return (parts.Length == 0 ? string.Empty : parts[0].ToLowerInvariant(), parts.Length > 1 ? parts[1] : string.Empty);
    }

    /// <summary>Clips only at a safe character boundary.</summary>
    /// <param name="text">Outgoing result.</param>
    /// <returns>Bounded text.</returns>
    private static string Bound(string text) => text.Length <= Limit ? text : $"{text[..(char.IsHighSurrogate(text[Limit - 1]) ? Limit - 1 : Limit)]}… See AgentGrid for the full result.";

    /// <summary>Checks the tenant, required identity and activity fields.</summary>
    /// <param name="message">Untrusted wire data.</param>
    /// <returns>Whether the shape and tenant match.</returns>
    private bool Valid(TeamsInbound? message) =>
        message is { Id.Length: > 0, Conversation.Length: > 0, Thread: not null, Text.Length: > 0 }
        && message.Tenant == tenant && message.User != Guid.Empty && (!message.Channel || message.Thread.Length > 0);

    /// <summary>Ensures removing a project stops access.</summary>
    /// <param name="chat">Existing binding.</param>
    /// <returns>Whether the project still exists.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private bool Available(Chat chat) => Array.Exists(host.Projects(), item => item.Id == chat.Grant.Project);

    /// <summary>Handles project selection separately from bound task commands.</summary>
    /// <param name="message">Authorized activity.</param>
    /// <param name="route">Current reply handle.</param>
    /// <returns>Command response.</returns>
    private TeamsReply Dispatch(TeamsInbound message, Guid route)
    {
        var key = (message.User, message.Conversation, message.Thread, message.Channel);
        _ = _chats.TryGetValue(key, out var chat);
        var (verb, rest) = Split(message.Text);
        if (verb == "help")
        {
            return new($"{SelectProject} Send start <task>, status, workers, steer <text> or worker <number> <text>. After completion, send followup <text> or new.");
        }

        if (verb is "projects" or "use")
        {
            var allowed = AllowedProjects(message);
            if (verb == "projects")
            {
                return new(allowed.Length == 0 ? "No configured projects are available." : Bound(string.Join("\n", Array.ConvertAll(allowed, static item => $"{item.Name} · {item.Id}"))));
            }

            var chosen = Choose(allowed, rest);
            if (chosen is null || !CanSelect(chat))
            {
                return new("Choose one available project by ID after your current task finishes.");
            }

            var grant = Array.Find(grants, item => item.Project == chosen.Id && Permits(item, message))!;
            _chats[key] = new(grant, route);
            return new($"Selected {chosen.Name}. Send start <task> to begin.");
        }

        if (chat is null || !Available(chat))
        {
            return new(SelectProject);
        }

        chat.Route = route;
        return Command(chat, verb, rest, message.Text);
    }

    /// <summary>Lists only granted projects.</summary>
    /// <param name="message">Verified user context.</param>
    /// <returns>Visible projects.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private TeamsProject[] AllowedProjects(TeamsInbound message) =>
        Array.FindAll(host.Projects(), project => Array.Exists(grants, grant => grant.Project == project.Id && Permits(grant, message)));

    /// <summary>Checks session capacity before binding.</summary>
    /// <param name="chat">Existing binding.</param>
    /// <returns>Whether space is available.</returns>
    private bool CanSelect(Chat? chat) => CanDetach(chat) && (chat is not null || _chats.Count < Capacity);

    /// <summary>Disallows abandoning active work.</summary>
    /// <param name="chat">Current binding.</param>
    /// <returns>Whether it may be replaced.</returns>
    private bool CanDetach(Chat? chat) => chat is null || chat.Task == Guid.Empty || host.Inspect(chat.Task) is not { Finished: false };

    /// <summary>Handles one conversation without using the desktop selection.</summary>
    /// <param name="chat">Current authorization.</param>
    /// <param name="verb">Command.</param>
    /// <param name="rest">Parameters.</param>
    /// <param name="text">Original prompt.</param>
    /// <returns>Command result.</returns>
    private TeamsReply Command(Chat chat, string verb, string rest, string text)
    {
        var current = chat.Task == Guid.Empty ? null : host.Inspect(chat.Task);
        return verb switch
        {
            "new" when CanDetach(chat) => chat.Reset(),
            "new" => new("Wait for the current task to finish."),
            "status" => current is null ? new("No task is available.") : Describe(chat, current),
            "workers" => Workers(current),
            "approve" or "deny" => Decide(chat, current, rest, verb == "approve"),
            "start" => Start(chat, current, rest, false),
            "followup" => Start(chat, current, rest, true),
            "steer" => Steer(chat, current, 0, rest),
            "worker" => Worker(chat, current, rest),
            _ when current is { Finished: false } => Steer(chat, current, 0, text),
            _ => Start(chat, current, text, chat.Task != Guid.Empty),
        };
    }

    /// <summary>Launches only in the selected project and only with explicit start rights.</summary>
    /// <param name="chat">Current grant.</param>
    /// <param name="current">Previous state.</param>
    /// <param name="text">Prompt.</param>
    /// <param name="follow">Reuse previous task context.</param>
    /// <returns>Submission confirmation.</returns>
    private TeamsReply Start(Chat chat, TeamsProgress? current, string text, bool follow)
    {
        if (!chat.Grant.Start || string.IsNullOrWhiteSpace(text) || current is { Finished: false } || (follow && current is null))
        {
            return new("Cannot start this task. Check start access, the prompt and the current task status.");
        }

        var id = host.Start(chat.Grant.Project, text, chat.Grant.Memory, follow ? chat.Task : Guid.Empty);
        if (id == Guid.Empty)
        {
            return new("The orchestrator did not accept this task.");
        }

        _ = chat.Reset();
        chat.Task = id;
        return new($"Task submitted · {id}. Send status or workers for details.");
    }

    /// <summary>Checks the numbered assignment before steering.</summary>
    /// <param name="chat">Current grant.</param>
    /// <param name="current">Task state.</param>
    /// <param name="rest">Number and request.</param>
    /// <returns>Steering result.</returns>
    private TeamsReply Worker(Chat chat, TeamsProgress? current, string rest)
    {
        var (number, text) = Split(rest);
        return int.TryParse(number, out var lane) && lane > 0 && current is not null && Array.Exists(current.Workers, worker => worker.Lane == lane)
            ? Steer(chat, current, lane, text)
            : new("Choose an active worker number from workers.");
    }

    /// <summary>Worker messages always go to the orchestrator without queueing.</summary>
    /// <param name="chat">Current grant.</param>
    /// <param name="current">Task state.</param>
    /// <param name="lane">Worker or orchestrator.</param>
    /// <param name="text">User guidance.</param>
    /// <returns>Submission result.</returns>
    private TeamsReply Steer(Chat chat, TeamsProgress? current, int lane, string text) =>
        chat.Grant.Steer && current is { Finished: false } && !string.IsNullOrWhiteSpace(text) && host.Steer(chat.Task, lane, text)
            ? new("Steering message submitted to the orchestrator.")
            : new("Cannot steer. Check permissions and active assignments.");

    /// <summary>Checks a single-use card against the current permission.</summary>
    /// <param name="chat">Current grant.</param>
    /// <param name="current">Task state.</param>
    /// <param name="ticket">Card token.</param>
    /// <param name="allow">User choice.</param>
    /// <returns>The decision result.</returns>
    private TeamsReply Decide(Chat chat, TeamsProgress? current, string ticket, bool allow)
    {
        if (chat.Grant.Approve && current is { Finished: false, ApprovalId.Length: > 0 } && ticket.Length > 0
            && ticket == chat.Ticket && current.ApprovalId == chat.Question)
        {
            chat.Ticket = string.Empty;
            if (host.Decide(chat.Task, current.ApprovalId, allow))
            {
                return new(allow ? "Permission approved." : "Permission denied.");
            }
        }

        return new("Permission unavailable or already answered. Check status.");
    }

    /// <summary>Transient state for one project conversation.</summary>
    /// <param name="grant">Project permissions.</param>
    /// <param name="route">Current reply route.</param>
    private sealed class Chat(TeamsGrant grant, Guid route)
    {
        /// <summary>Gets the session permissions.</summary>
        internal TeamsGrant Grant { get; } = grant;

        /// <summary>Gets or sets the last verified reply route.</summary>
        internal Guid Route { get; set; } = route;

        /// <summary>Gets or sets the bound task.</summary>
        internal Guid Task { get; set; }

        /// <summary>Gets a value indicating whether final progress has been reported.</summary>
        internal bool Finished { get; private set; }

        /// <summary>Gets or sets the outstanding permission identity.</summary>
        internal string Question { get; set; } = string.Empty;

        /// <summary>Gets or sets the single-use card handle.</summary>
        internal string Ticket { get; set; } = string.Empty;

        /// <summary>Gets or sets the last published progress signature.</summary>
        private string Previous { get; set; } = string.Empty;

        /// <summary>Detaches completed work.</summary>
        /// <returns>The confirmation.</returns>
        internal TeamsReply Reset()
        {
            Task = Guid.Empty;
            Previous = string.Empty;
            Question = string.Empty;
            Ticket = string.Empty;
            Finished = false;
            return new("Ready for a new task.");
        }

        /// <summary>Tracks a state transition.</summary>
        /// <param name="current">Most recent state.</param>
        /// <returns>Whether a notification is due.</returns>
        internal bool Changed(TeamsProgress current)
        {
            var next = $"{current.Status}|{current.Finished}|{current.ApprovalId}|{current.Workers.Length}";
            if (next == Previous)
            {
                return false;
            }

            Previous = next;
            Finished = current.Finished;
            return true;
        }
    }
}
