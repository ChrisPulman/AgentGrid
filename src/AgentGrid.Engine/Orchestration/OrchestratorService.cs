// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Leads the tasks of this host and stands by for the tasks of others.</summary>
internal sealed class OrchestratorService : IAsyncDisposable
{
    /// <summary>The most finished tasks to remember.</summary>
    private const int MaxFinished = 40;

    /// <summary>How often to look after the tasks.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>Guards the tasks.</summary>
    private readonly Lock _gate = new();

    /// <summary>The tasks this host leads or has led.</summary>
    private readonly OrderedDictionary<Guid, ActiveTask> _tasks = [];

    /// <summary>The tasks this host may take over.</summary>
    private readonly Dictionary<Guid, StandbyTask> _standbys = [];

    /// <summary>Counts changes of the list of tasks.</summary>
    private readonly StateSignal<int> _changes = new(0);

    /// <summary>This host.</summary>
    private readonly Guid _selfId;

    /// <summary>The name of this host.</summary>
    private readonly string _selfName;

    /// <summary>The owner's settings.</summary>
    private readonly OwnerSettings _settings;

    /// <summary>The node's folder.</summary>
    private readonly NodeStore _store;

    /// <summary>The files that belong to prompts.</summary>
    private readonly FileStore _files;

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>The links to the hosts.</summary>
    private readonly PeerHosts _hosts;

    /// <summary>What comes after the tasks.</summary>
    private readonly QueueBook _queues;

    /// <summary>The host owner enables this local journal outside project settings.</summary>
    private readonly LifecycleHooks? _hooks;

    /// <summary>Initializes a new instance of the <see cref="OrchestratorService"/> class.</summary>
    /// <param name="self">This host.</param>
    /// <param name="selfEndpoint">Gets how to reach this host's own server.</param>
    /// <param name="settings">The owner's settings.</param>
    /// <param name="store">The node's folder.</param>
    /// <param name="grid">The other hosts.</param>
    /// <param name="files">The files that belong to prompts.</param>
    /// <param name="timeProvider">The clock.</param>
    public OrchestratorService(
        NodeIdentity self,
        Func<NodeEndpoint> selfEndpoint,
        OwnerSettings settings,
        NodeStore store,
        GridDirectory grid,
        FileStore files,
        TimeProvider timeProvider)
    {
        _files = files;
        (_selfId, _selfName) = (self.Id, self.Name);
        _settings = settings;
        _store = store;
        _timeProvider = timeProvider;
        _hosts = new(self, selfEndpoint, grid, OnPeerRuns, timeProvider);
        _queues = new(store);
        _hooks = LifecycleHooks.Load(store.Folder);
    }

    /// <summary>Gets a signal that changes with the list of tasks.</summary>
    public IObservable<int> Changes => _changes;

    /// <summary>Gets a value indicating whether there are tasks to lead or to stand by for.</summary>
    public bool HasWork => !IsIdle();

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await SuspendAsync().ConfigureAwait(false);
        if (_hooks is not null)
        {
            await _hooks.DrainAsync().ConfigureAwait(false);
        }

        await _hosts.DisposeAsync().ConfigureAwait(false);
        lock (_gate)
        {
            foreach (var task in _tasks.Values)
            {
                task.Dispose();
            }

            _tasks.Clear();
        }

        _changes.Dispose();
    }

    /// <summary>Starts a task for a master. A repeated request only attaches the master.</summary>
    /// <param name="request">The task.</param>
    /// <param name="follower">The master, or <see langword="null"/> when this host starts the task by itself.</param>
    internal void Start(TaskRequest request, FrameSender? follower)
    {
        var state = new TaskState { Request = request, Active = FindOwn(request), Session = request.SessionId };
        new ProjectPolicies(_store.Folder).RequireSupported(request.Project?.Id ?? Guid.Empty, request.Project?.FindFolder(_selfId) ?? string.Empty);
        ActiveTask task;
        lock (_gate)
        {
            if (_tasks.TryGetValue(request.TaskId, out var existing))
            {
                if (follower is not null)
                {
                    existing.Log.Attach(follower, 0);
                }

                return;
            }

            task = Add(state);
            if (follower is not null)
            {
                task.Log.Attach(follower, 0);
            }
        }

        if (state.Active < 0)
        {
            state.IsFinished = true;
            state.End = new(RunPhase.Failed, RunFailure.Refused, "None of the orchestrators is on this host.");
            task.Work = Task.CompletedTask;
            task.Log.SetPhase(0, state.End);
        }
        else
        {
            Launch(task);
        }

        Announce();
    }

    /// <summary>Accepts the state of a task from its leader. This host starts when the state names it as the new leader.</summary>
    /// <param name="state">The state.</param>
    internal void Receive(TaskState state)
    {
        var id = state.Request.TaskId;
        ActiveTask? started = null;
        lock (_gate)
        {
            if (_standbys.TryGetValue(id, out var standby) && standby.State.Epoch > state.Epoch)
            {
                // A leader that was away does not know yet that another one took over.
                return;
            }

            _ = _standbys.Remove(id);
            var current = _tasks.GetValueOrDefault(id);
            if (state.IsFinished || (current is { State: { } known } && known.Epoch >= state.Epoch))
            {
                return;
            }

            current?.Stop(TaskEnd.TakenOver);
            if (state.Leader.HostId == _selfId)
            {
                started = Replace(state);
            }
            else
            {
                _standbys[id] = new(state, _timeProvider.GetTimestamp());
            }
        }

        if (started is null)
        {
            return;
        }

        Launch(started);
        Announce();
    }

    /// <summary>Applies a reviewed budget only while a task is held, before waking its orchestration loop.</summary>
    /// <param name="change">The replacement policy.</param>
    internal void SetBudget(TaskBudgetChange change)
    {
        if (change.Budget is { IsValid: false } || Find(change.TaskId) is not { IsDone: false, State.IsPaused: true } task)
        {
            return;
        }

        task.State.Request = task.State.Request with { Budget = change.Budget };
        task.State.BudgetPause = string.Empty;
        task.State.BudgetWarned = false;
        Save(task);
        task.Log.Activity(0, new("Budget reviewed", "The user applied a replacement task budget and requested a resume."));
        task.State.Pause.Set(false);
    }

    /// <summary>Finds a task.</summary>
    /// <param name="taskId">The task.</param>
    /// <returns>The task, or <see langword="null"/> when this host does not lead it.</returns>
    internal ActiveTask? Find(Guid taskId)
    {
        lock (_gate)
        {
            return _tasks.GetValueOrDefault(taskId);
        }
    }

    /// <summary>Passes a message of the user to a task that works. The orchestrator reads it before its next turn.</summary>
    /// <param name="taskId">The task.</param>
    /// <param name="text">The message.</param>
    /// <param name="files">The files already uploaded to this host.</param>
    internal void Tell(Guid taskId, string text, Attachment[]? files = null)
    {
        // The master keeps the text until it sees it among the events of the task.
        if ((text.Length == 0 && files is not { Length: > 0 }) || Find(taskId) is not { IsDone: false } task)
        {
            return;
        }

        if (files is { Length: > 0 })
        {
            task.State.AddSteeringFiles(files);
        }

        text = text.Length > 0 ? text : "Read the attached files.";
        if (!task.State.Messages.Add(text))
        {
            return;
        }

        Save(task);
        task.Log.Activity(0, new(RunActivity.UserMessage, text));
    }

    /// <summary>Takes what the user wants done after a task. When the task is done already, the first one starts now.</summary>
    /// <param name="taskId">The task.</param>
    /// <param name="queue">What to do next.</param>
    internal void SetQueue(Guid taskId, QueuedTask[] queue)
    {
        ActiveTask? task;
        lock (_gate)
        {
            task = _tasks.GetValueOrDefault(taskId);
            if (task is null || task.State.IsFollowed)
            {
                // The master learns about the task that follows and sends the rest of its queue for that one.
                return;
            }

            task.State.SetQueue(queue);
            _queues.Keep(task.State);
        }

        if (task.Log.Phase.IsFinished)
        {
            GoOn(task);
        }
    }

    /// <summary>Looks for questions that wait for the user while no master shows them.</summary>
    /// <param name="known">The numbers of the questions that were found before. New ones are added.</param>
    /// <returns>Whether there is a new one that no master shows.</returns>
    internal bool FindQuestions(HashSet<int> known)
    {
        lock (_gate)
        {
            var isNew = false;
            foreach (var task in _tasks.Values)
            {
                isNew |= task.Log.FindQuestions(known);
            }

            return isNew;
        }
    }

    /// <summary>Forgets a finished task.</summary>
    /// <param name="taskId">The task.</param>
    internal void Forget(Guid taskId)
    {
        lock (_gate)
        {
            _ = _tasks.TryGetValue(taskId, out var task);
            if (task is { IsDone: false })
            {
                return;
            }

            CheckpointDeletion.Forget(_store.Folder, taskId, _selfId);
            if (task is null)
            {
                return;
            }

            _store.DeleteTask(taskId);
            _queues.Forget(taskId);
            _ = _tasks.Remove(taskId);
            task.Dispose();
        }

        Announce();
    }

    /// <summary>Removes a peer from every task.</summary>
    /// <param name="follower">The peer.</param>
    internal void Detach(FrameSender follower)
    {
        lock (_gate)
        {
            foreach (var task in _tasks.Values)
            {
                task.Log.Detach(follower);
            }
        }
    }

    /// <summary>Lists the tasks this host leads or has led.</summary>
    /// <returns>The tasks.</returns>
    internal RunSummary[] Snapshot()
    {
        lock (_gate)
        {
            var items = new List<RunSummary>(_tasks.Count);
            foreach (var task in _tasks.Values)
            {
                if (task.End != TaskEnd.TakenOver)
                {
                    items.Add(Describe(task));
                }
            }

            return [.. items];
        }
    }

    /// <summary>Continues saved tasks and looks after the tasks of other hosts.</summary>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends with the host.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        Resume();
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            if (await _hosts.CloseAsync(IsIdle).ConfigureAwait(false))
            {
                continue;
            }

            await _hosts.OpenAsync().ConfigureAwait(false);
            TakeOverLostTasks();
        }
    }

    /// <summary>Stops the work without ending the tasks, so that they continue when the host starts again.</summary>
    /// <returns>A task that ends when the work has stopped.</returns>
    internal async Task SuspendAsync()
    {
        List<Task> work = [];
        lock (_gate)
        {
            foreach (var task in _tasks.Values)
            {
                task.Stop(TaskEnd.Suspended);
                work.Add(task.Work ?? Task.CompletedTask);
            }
        }

        await Task.WhenAll(work).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Records the outcome of a task that ended before this host was restarted, for masters that have not seen it.</summary>
    /// <param name="task">The task.</param>
    private static void Show(ActiveTask task)
    {
        var state = task.State;
        if (state.Session.Length > 0)
        {
            task.Log.Session(0, state.Session);
        }

        if (state.Result.Length > 0)
        {
            task.Log.Text(0, OutputChannel.Answer, System.Text.Encoding.UTF8.GetBytes(state.Result));
        }

        task.Log.SetPhase(0, state.End);
        task.Work = Task.CompletedTask;
    }

    /// <summary>Describes a task, with its project and leader, so that a master that was started later knows them too.</summary>
    /// <param name="task">The task.</param>
    /// <returns>The description.</returns>
    private RunSummary Describe(ActiveTask task)
    {
        var request = task.State.Request;
        return new(request.TaskId, IsTask: true, task.Log.Id, task.State.Epoch, task.Log.Phase, request.Prompt)
        {
            Project = request.Project,
            Leader = DescribeLeader(task.State),
            PreviousId = request.PreviousId,
            BranchSourceId = request.BranchSourceId,
            OrderId = request.OrderId,
        };
    }

    /// <summary>Names the node that leads a task and its host.</summary>
    /// <param name="state">The task.</param>
    /// <returns>The names, or an empty string when none of the orchestrators is on this host.</returns>
    private string DescribeLeader(TaskState state)
    {
        if (state.Active < 0)
        {
            return string.Empty;
        }

        // The links are only open while there is something to do, but this host always knows its own name.
        var leader = state.Leader;
        var host = leader.HostId == _selfId ? _selfName : _hosts.Find(leader.HostId)?.Member.Name;
        return host is null ? leader.Name : $"{leader.Name} on {host}";
    }

    /// <summary>Continues the tasks this host was leading when it stopped.</summary>
    private void Resume()
    {
        foreach (var state in _store.LoadTasks())
        {
            if (state.Leader.HostId != _selfId)
            {
                _store.DeleteTask(state.Request.TaskId);
                continue;
            }

            ActiveTask task;
            state.SetQueue(_queues.Get(state.Request.TaskId));
            lock (_gate)
            {
                task = Add(state);
            }

            if (state.IsFinished)
            {
                Show(task);
                GoOn(task);
            }
            else
            {
                Launch(task);
            }
        }

        Announce();
    }

    /// <summary>Finds the first orchestrator on this host.</summary>
    /// <param name="request">The task.</param>
    /// <returns>Its place, or a negative number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int FindOwn(TaskRequest request) => Array.FindIndex(request.Orchestrators, item => item.HostId == _selfId);

    /// <summary>Remembers a task and forgets the oldest finished one when there are too many.</summary>
    /// <param name="state">The state to start from.</param>
    /// <returns>The task.</returns>
    private ActiveTask Add(TaskState state)
    {
        for (var index = 0; _tasks.Count > MaxFinished && index < _tasks.Count; index++)
        {
            var oldest = _tasks.GetAt(index).Value;
            if (!oldest.IsDone)
            {
                continue;
            }

            _tasks.RemoveAt(index);
            _store.DeleteTask(oldest.State.Request.TaskId);
            _queues.Forget(oldest.State.Request.TaskId);
            oldest.Dispose();
            break;
        }

        var task = new ActiveTask(state, _hooks);
        _tasks.Add(state.Request.TaskId, task);
        return task;
    }

    /// <summary>Remembers a task that comes back to this host.</summary>
    /// <param name="state">The state to start from.</param>
    /// <returns>The task.</returns>
    private ActiveTask Replace(TaskState state)
    {
        _ = _tasks.Remove(state.Request.TaskId);
        _queues.Keep(state);
        return Add(state);
    }

    /// <summary>Starts the work on a task.</summary>
    /// <param name="task">The task.</param>
    private void Launch(ActiveTask task)
    {
        var runner = new TaskRunner(task.State, task.Log, _hosts, _settings.Current.Orchestrator, _files, _timeProvider, () => Save(task)) { Policies = new(_store.Folder) };
        task.Work = Task.Run(async () =>
        {
            try
            {
                await runner.RunAsync(
                    () => task.End,
                    task.Stopping,
                    folder => CheckpointDeletion.Remember(_store.Folder, task.State.Request.TaskId, folder)).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Whatever went wrong, the masters wait for an end.
                task.Log.SetPhase(0, new(RunPhase.Failed, RunFailure.Agent, exception.Message));
            }

            Announce();
            GoOn(task);
        });
    }

    /// <summary>Starts what comes next once a task is done. This needs no master.</summary>
    /// <param name="task">The task.</param>
    private void GoOn(ActiveTask task)
    {
        ActiveTask next;
        lock (_gate)
        {
            if (task.State.CreateNext() is not { } state)
            {
                return;
            }

            next = Add(state);
            _queues.Keep(state);
            _queues.Keep(task.State);
        }

        // The new task is written first. So a host that stops here neither loses it nor starts it twice.
        Save(next);
        Save(task);
        Launch(next);
        Announce();
    }

    /// <summary>Tells the peers that the list of tasks changed.</summary>
    private void Announce()
    {
        lock (_gate)
        {
            _changes.Value++;
        }
    }

    /// <summary>Saves a task here and on the hosts of the other orchestrators.</summary>
    /// <param name="task">The task.</param>
    private void Save(ActiveTask task)
    {
        // The other hosts only need to know that the task has ended.
        var state = task.State;
        var result = state.Result;
        state.Result = string.Empty;
        var content = JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState);
        task.Keep(content);
        state.Result = result;
        try
        {
            _store.SaveTask(state.Request.TaskId, result.Length == 0 ? content : JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState));
        }
        catch (IOException exception)
        {
            // A full disk must not end the task. It only would not survive a restart now.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }

        foreach (var orchestrator in state.Request.Orchestrators)
        {
            Send(task, _hosts.Find(orchestrator.HostId));
        }

        if (task.ShownLeader == state.Active)
        {
            return;
        }

        // The user has to know who asks for an approval.
        task.ShownLeader = state.Active;
        Announce();
    }

    /// <summary>Sends the state of a task to another host.</summary>
    /// <param name="task">The task.</param>
    /// <param name="host">The host.</param>
    private void Send(ActiveTask task, PeerHost? host)
    {
        new ProjectPolicies(_store.Folder).RequireSupported(task.State.Request.Project?.Id ?? Guid.Empty, task.State.ProjectFolder);
        var content = task.Checkpoint;
        if (host is not null && host.Member.HostId != _selfId && content.Length is > 0 and < ProtocolLimits.MaxPayload)
        {
            _ = host.SendCheckpoint(content);
        }
    }

    /// <summary>Checks whether there is nothing to do.</summary>
    /// <returns>Whether no task needs the other hosts.</returns>
    private bool IsIdle()
    {
        lock (_gate)
        {
            foreach (var task in _tasks.Values)
            {
                if (!task.IsDone)
                {
                    return false;
                }
            }

            return _standbys.Count == 0;
        }
    }

    /// <summary>Checks whether another host that knows a task is in charge of it.</summary>
    /// <param name="state">The task as it is here.</param>
    /// <param name="epoch">How often it has changed hands as the other host knows it.</param>
    /// <returns>Whether it is.</returns>
    private bool IsBehind(TaskState state, int epoch) =>
        epoch > state.Epoch || (epoch == state.Epoch && (state.Active < 0 || state.Leader.HostId != _selfId));

    /// <summary>Compares the tasks of another host with the ones here.</summary>
    /// <param name="host">The other host.</param>
    /// <param name="runs">Its runs and tasks.</param>
    /// <param name="isFirst">Whether the host was just connected.</param>
    private void OnPeerRuns(PeerHost host, RunSummary[] runs, bool isFirst)
    {
        if (host.Member.HostId == _selfId)
        {
            return;
        }

        lock (_gate)
        {
            foreach (var task in _tasks.Values)
            {
                var other = Array.Find(runs, run => run.IsTask && run.RunId == task.State.Request.TaskId);
                if (other is not null && IsBehind(task.State, other.Epoch))
                {
                    task.Stop(TaskEnd.TakenOver);
                    _store.DeleteTask(task.State.Request.TaskId);
                }
                else if (isFirst && !task.IsDone && Array.Exists(task.State.Request.Orchestrators, item => item.HostId == host.Member.HostId))
                {
                    Send(task, host);
                }
            }
        }
    }

    /// <summary>Takes over the tasks whose leader has been unreachable for too long.</summary>
    private void TakeOverLostTasks()
    {
        List<ActiveTask> lost = [];
        lock (_gate)
        {
            foreach (var (id, standby) in _standbys)
            {
                if (_hosts.Find(standby.State.Leader.HostId) is { IsOnline: true })
                {
                    standby.ContactAt = _timeProvider.GetTimestamp();
                    continue;
                }

                var (next, rank) = FindSuccessor(standby.State);
                var patience = TimeSpan.FromSeconds((double)_settings.Current.Orchestrator.TakeoverSeconds * rank);
                if (next < 0 || _timeProvider.GetElapsedTime(standby.ContactAt) < patience)
                {
                    continue;
                }

                standby.State.SwitchTo(next);
                standby.State.Epoch++;
                _ = _standbys.Remove(id);
                lost.Add(Replace(standby.State));
            }
        }

        foreach (var task in lost)
        {
            task.Log.Activity(0, new("New orchestrator", $"The last orchestrator was lost. {task.State.Leader.Name} takes over."));
            Launch(task);
            Announce();
        }
    }

    /// <summary>Finds the orchestrator on this host that continues a task.</summary>
    /// <param name="state">The task.</param>
    /// <returns>Its place, or a negative number, and how many hosts in line are asked no later than this one.</returns>
    private (int Next, int Rank) FindSuccessor(TaskState state)
    {
        var orchestrators = state.Request.Orchestrators;
        var before = new HashSet<Guid>();
        for (var step = 1; step < orchestrators.Length; step++)
        {
            var index = (state.Active + step) % orchestrators.Length;
            var hostId = orchestrators[index].HostId;
            if (hostId == state.Leader.HostId || !state.CanLead(orchestrators[index]))
            {
                continue;
            }

            _ = before.Add(hostId);
            if (hostId == _selfId)
            {
                return (index, before.Count);
            }
        }

        return (-1, 0);
    }
}
