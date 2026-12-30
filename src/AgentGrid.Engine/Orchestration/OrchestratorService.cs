// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Runs;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Leads the tasks of this host and stands by for the tasks of others.</summary>
internal sealed partial class OrchestratorService : IAsyncDisposable
{
    /// <summary>The most finished tasks to remember.</summary>
    private const int MaxFinished = 40;

    /// <summary>How often to look after the tasks.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>Guards the tasks.</summary>
    private readonly Lock _gate = new();

    /// <summary>The tasks this host leads or has led.</summary>
    private readonly OrderedDictionary<Guid, ActiveTask> _tasks = [];

    /// <summary>Retains ownership while provider attempts may outlive a forgotten task summary.</summary>
    private readonly Dictionary<Guid, string> _botOwners = [];

    /// <summary>All turns of a conversation use the same serialised access to its store.</summary>
    private readonly Dictionary<(Guid Id, int Generation), TaskMemory> _memory = [];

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

    /// <summary>The local masters and their separate peer credentials.</summary>
    private readonly GridDirectory _grid;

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
        _grid = grid;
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
        foreach (var authority in _memory.Values)
        {
            await authority.DisposeAsync().ConfigureAwait(false);
        }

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

    /// <summary>Resolves a Master operation against the local leader's state, never a caller-selected path.</summary>
    /// <param name="master">The authenticated local master credential hash.</param>
    /// <param name="taskId">The selected task.</param>
    /// <param name="operation">The requested action.</param>
    /// <param name="text">Input for the action.</param>
    /// <param name="cancellationToken">Stops the call.</param>
    /// <returns>The bounded response from the shared host.</returns>
    /// <exception cref="IOException">The task does not belong to this host or has no shared memory.</exception>
    internal async Task<string> MemoryAsync(string master, Guid taskId, string operation, string text, CancellationToken cancellationToken)
    {
        if (operation is HostCalls.EnableLocalMemory or HostCalls.EnableCloudMemory)
        {
            await EnableMemoryAsync(master, taskId, operation, text, cancellationToken).ConfigureAwait(false);
            operation = "status";
            text = string.Empty;
        }

        TaskMemory memory;
        TaskState state;
        lock (_gate)
        {
            var task = RequireMemoryOwner(master, taskId);

            if (!task.State.Request.SharedMemory)
            {
                throw new IOException(HostCalls.MemoryDisabled);
            }

            memory = task.State.Memory ?? throw new IOException(HostCalls.MemoryUnavailable);
            state = task.State;
        }

        var response = await memory.ExecuteAsync(operation, text, "Master", cancellationToken).ConfigureAwait(false);
        if (state.IsFinished)
        {
            await memory.IdleAsync().ConfigureAwait(false);
        }

        return operation == "status"
            ? MemoryProviderStatus.Describe(_selfName, state, _hosts, response)
            : response;
    }

    /// <summary>Starts a task for a master. A repeated request only attaches the master.</summary>
    /// <param name="request">The task.</param>
    /// <param name="follower">The master, or <see langword="null"/> when this host starts the task by itself.</param>
    /// <param name="master">The locally authenticated master credential hash.</param>
    /// <exception cref="InvalidOperationException">Bot continuations require their approved policy.</exception>
    internal void Start(TaskRequest request, FrameSender? follower, string master = "")
    {
        if (request.ExternalClient != Guid.Empty)
        {
            throw new InvalidOperationException("Launch external tasks through their fixed policy.");
        }

        StartCore(request, follower, master);
    }

    /// <summary>Accepts the state of a task from its leader. This host starts when the state names it as the new leader.</summary>
    /// <param name="state">The state.</param>
    /// <param name="master">The master that introduced the authenticated peer locally.</param>
    /// <param name="host">The authenticated peer host.</param>
    internal void Receive(TaskState state, string master = "", Guid host = default)
    {
        var id = state.Request.TaskId;
        if (!AcceptsCheckpoint(state))
        {
            return;
        }

        ActiveTask? started = null;
        lock (_gate)
        {
            if (!SetMemoryMaster(state, master) || !IsMemorySender(state, host))
            {
                return;
            }

            if (_standbys.TryGetValue(id, out var standby)
                && !AcceptsStandbyUpdate(standby.State, state, host))
            {
                // A leader that was away does not know yet that another one took over.
                return;
            }

            _ = _standbys.Remove(id);
            var current = _tasks.GetValueOrDefault(id);
            if (!CanAcceptCheckpoint(state, current))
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
                _store.SaveStandby(state);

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

        using (task.State.EnterMemoryScope())
        {
            task.State.Request = task.State.Request with { Budget = change.Budget };
        }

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

    /// <summary>Applies an owner-confirmed device to future turns without issuing access.</summary>
    /// <param name="master">Authenticated pairing hash.</param>
    /// <param name="id">The live task.</param>
    /// <param name="device">The selected local virtual device.</param>
    /// <returns>Whether the running task accepted the choice.</returns>
    internal bool SelectTaskDevice(string master, Guid id, TaskDevice device)
    {
        if (Find(id) is not { IsDone: false, End: TaskEnd.None } task || !SameMaster(master, task.State.MemoryMaster)
            || task.State.IsFinished || !CanSelectDevice(task.State, device))
        {
            return false;
        }

        const string message = "Use the confirmed emulator on its selected host for this task. Device access still requires approval.";
        if (!task.State.Messages.Add(message, () =>
        {
            task.State.ConfirmedDevice = device;
            task.Log.Activity(0, new(RunActivity.UserMessage, message));
        }))
        {
            return false;
        }

        Save(task);
        Announce();
        return true;
    }

    /// <summary>Passes a message of the user to a task that works. The orchestrator reads it before its next turn.</summary>
    /// <param name="taskId">The task.</param>
    /// <param name="text">The message.</param>
    /// <param name="files">The files already uploaded to this host.</param>
    internal void Tell(Guid taskId, string text, Attachment[]? files = null)
    {
        // The master keeps the text until it sees it among the events of the task.
        if (DraftSecrets.Contains(text) || (text.Length == 0 && files is not { Length: > 0 }) || Find(taskId) is not { IsDone: false } task)
        {
            return;
        }

        if (files is { Length: > 0 })
        {
            task.State.AddSteeringFiles(files);
        }

        text = text.Length > 0 ? text : "Read the attached files.";
        if (task.State.Messages.Add(text, () => task.Log.Activity(0, new(RunActivity.UserMessage, text))))
        {
            Save(task);
        }
    }

    /// <summary>Takes what the user wants done after a task. When the task is done already, the first one starts now.</summary>
    /// <param name="taskId">The task.</param>
    /// <param name="queue">What to do next.</param>
    internal void SetQueue(Guid taskId, QueuedTask[] queue)
    {
        if (Array.Exists(queue, static task => DraftSecrets.Contains(task.Prompt)))
        {
            return;
        }

        ActiveTask? task;
        lock (_gate)
        {
            task = _tasks.GetValueOrDefault(taskId);
            if (task is null || task.State.IsFollowed || task.State.Request.ExternalClient != Guid.Empty)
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
    /// <param name="master">Authenticated caller, or empty for a peer host.</param>
    /// <returns>The visible tasks.</returns>
    internal RunSummary[] Snapshot(string master = "")
    {
        lock (_gate)
        {
            var items = new List<RunSummary>(_tasks.Count);
            foreach (var task in _tasks.Values)
            {
                if (task.End != TaskEnd.TakenOver && BotGuard.Allows(task.State, master))
                {
                    items.Add(Describe(task) with { ConfirmedDevice = SameMaster(master, task.State.MemoryMaster) ? task.State.ConfirmedDevice : null });
                }
            }

            return [.. items];
        }
    }

    /// <summary>Checks ordinary wire access to a task without exposing its content.</summary>
    /// <param name="id">Task identity.</param>
    /// <param name="master">Authenticated local credential hash.</param>
    /// <returns>Whether the caller may read or control the task.</returns>
    internal bool AllowsTask(Guid id, string master)
    {
        lock (_gate)
        {
            return !_botOwners.TryGetValue(id, out var owner) || SameMaster(owner, master);
        }
    }

    /// <summary>Resolves device authority for an active task on the private provider link.</summary>
    /// <param name="id">Task identity.</param>
    /// <returns>The paired owner of the active user task, or null.</returns>
    internal string? DeviceOwner(Guid id)
    {
        lock (_gate)
        {
            return _tasks.TryGetValue(id, out var task) && task.State.Request.BotId == Guid.Empty && task.State.Request.ExternalClient == Guid.Empty
                && task.State.MemoryMaster.Length > 0 ? task.State.MemoryMaster : null;
        }
    }

    /// <summary>Checks whether queued or resumed work would inherit a bot policy.</summary>
    /// <param name="id">Task identity.</param>
    /// <returns>Whether the retained task is a bot run.</returns>
    internal bool IsBotTask(Guid id)
    {
        lock (_gate)
        {
            return _botOwners.ContainsKey(id);
        }
    }

    /// <summary>Gets local authority only for an already registered bot parent.</summary>
    /// <param name="id">Known parent task.</param>
    /// <returns>The retained owner or an empty value.</returns>
    internal string BotMaster(Guid id)
    {
        lock (_gate)
        {
            return _botOwners.GetValueOrDefault(id) ?? string.Empty;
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

    /// <summary>Checks the locally authenticated master without accepting an empty authority.</summary>
    /// <param name="left">The first master hash.</param>
    /// <param name="right">The second master hash.</param>
    /// <returns>Whether they identify the same master.</returns>
    private static bool SameMaster(string left, string right) => left.Length > 0 && right.Length > 0 && Secrets.AreEqual(left, right);

    /// <summary>Checks whether a master may attach to an existing task.</summary>
    /// <param name="state">The existing task.</param>
    /// <param name="master">The authenticated master.</param>
    /// <returns>Whether attaching is permitted.</returns>
    private static bool CanAttach(TaskState state, string master) => BotGuard.Allows(state, master) && (!state.Request.SharedMemory || SameMaster(master, state.MemoryMaster));

    /// <summary>Checks that a continuation belongs to the same local master and project.</summary>
    /// <param name="state">The requested continuation.</param>
    /// <param name="previous">The previous task.</param>
    /// <returns>Whether memory can be reused.</returns>
    private static bool IsSameConversation(TaskState state, TaskState previous) =>
        (previous.Request.Project?.Id, Guid.Empty) == (state.Request.Project?.Id, state.Request.BranchSourceId)
        && SameMaster(state.MemoryMaster, previous.MemoryMaster);

    /// <summary>Accepts an authenticated leader's new binding on its own standby only.</summary>
    /// <param name="prior">Existing standby.</param>
    /// <param name="next">Authenticated checkpoint.</param>
    /// <param name="host">Sending peer.</param>
    /// <returns>Whether the previous authority and scope are preserved.</returns>
    private static bool AcceptsStandbyUpdate(TaskState prior, TaskState next, Guid host) =>
        !next.IsStaleComparedTo(prior)
        || (!prior.Request.SharedMemory && next.Request.SharedMemory && next.MemoryGeneration == 0 && next.MemorySnapshot is null
            && (prior.Epoch, prior.Leader.HostId, next.Leader.HostId) == (next.Epoch, host, host)
            && (prior.Request.Project?.Id, prior.Request.MasterHostId) == (next.Request.Project?.Id, next.Request.MasterHostId)
            && SameMaster(prior.MemoryMaster, next.MemoryMaster));

    /// <summary>Rejects finished or non-advancing checkpoints.</summary>
    /// <param name="state">The incoming task state.</param>
    /// <param name="current">The active task, if any.</param>
    /// <returns>Whether the checkpoint can replace it.</returns>
    private static bool CanAcceptCheckpoint(TaskState state, ActiveTask? current) =>
        !state.IsFinished && (current is not { State: { } known } || state.CanReplace(known));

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

    /// <summary>Checks the original task scope and the current host catalogue.</summary>
    /// <param name="state">The active task.</param>
    /// <param name="device">Proposed target.</param>
    /// <returns>Whether an eligible local provider participates.</returns>
    private bool CanSelectDevice(TaskState state, TaskDevice device)
    {
        var request = state.Request;
        if (request.BotId != Guid.Empty || request.ExternalClient != Guid.Empty || !TaskDevice.IsVirtual(device.TargetId)
            || state.Active < 0 || state.Leader.HostId != _selfId)
        {
            return false;
        }

        if (request.Device is { } original && original != device && original != new TaskDevice(device.HostId, "auto"))
        {
            return false;
        }

        var host = _hosts.Find(device.HostId);
        return Array.Exists(request.Orchestrators, Local) || Array.Exists(request.Workers, Local);

        bool Local(NodeProfile profile) => profile.HostId == device.HostId && host?.FindAgent(profile.InstallationId) is { IsHosted: false };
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
            Device = request.Device,
            Leader = DescribeLeader(task.State),
            Route = task.State.Active < 0 ? null : LeaderRoute.From(task.State.Leader),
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
            state.MemoryMaster = _store.LoadTaskMaster(state.Request.TaskId);
            if (BotGuard.Recover(state) || ExternalTaskPolicy.Recover(state))
            {
                RestoreBot(state);
                continue;
            }

            RecoverMemoryTransfer(state);
            if (state.Leader.HostId != _selfId && state.MemorySnapshot is not null)
            {
                // An unacknowledged handover must only be retried to its named successor.
                lock (_gate)
                {
                    var pending = Add(state);
                    pending.Keep(JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState));
                    pending.Work = Task.CompletedTask;
                    Send(pending, _hosts.Find(state.Leader.HostId));
                }

                continue;
            }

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

    /// <summary>Restores a bot's terminal history without launching or following its queue.</summary>
    /// <param name="state">The interrupted or finished bot checkpoint.</param>
    private void RestoreBot(TaskState state)
    {
        lock (_gate)
        {
            var task = Add(state);
            Show(task);
            _queues.Forget(state.Request.TaskId);
            _store.SaveTask(state.Request.TaskId, JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState));
        }
    }

    /// <summary>Reconstructs a sealed handover if the process stopped before saving its task checkpoint.</summary>
    /// <param name="state">The last saved task.</param>
    /// <exception cref="IOException">The sealed successor is absent from the checkpoint.</exception>
    private void RecoverMemoryTransfer(TaskState state)
    {
        if (!state.Request.SharedMemory || state.IsFinished || state.MemoryId == Guid.Empty || state.Leader.HostId != _selfId)
        {
            return;
        }

        var key = (state.MemoryId, state.MemoryGeneration);
        ref var memory = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_memory, key, out _);
        memory ??= new(_store.Folder, state.Binding, _timeProvider);

        if (memory.PendingTask != state.Request.TaskId || memory.PendingSuccessor is not { } successor)
        {
            return;
        }

        var next = Array.FindIndex(state.Request.Orchestrators, item => item.HostId == successor);
        if (next < 0)
        {
            throw new IOException("The sealed memory successor is absent from the task. Restore the original task checkpoint before resuming.");
        }

        state.MemorySnapshot = memory.ReadRelease(successor);
        state.MemoryGeneration = checked(state.MemoryGeneration + 1);
        state.SwitchTo(next);
        state.Epoch = checked(state.Epoch + 1);
        _store.SaveTask(state.Request.TaskId, JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState));
    }

    /// <summary>Finds the first orchestrator on this host.</summary>
    /// <param name="request">The task.</param>
    /// <returns>Its place, or a negative number.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int FindOwn(TaskRequest request) => Array.FindIndex(request.Orchestrators, item => item.HostId == _selfId);

    /// <summary>Checks that only a sealed handover can promote this host.</summary>
    /// <param name="state">The incoming checkpoint.</param>
    /// <returns>Whether the checkpoint has the necessary binding.</returns>
    private bool AcceptsMemory(TaskState state) =>
        !state.Request.SharedMemory || (state.MemoryId != Guid.Empty && state.Active >= 0 && state.Active < state.Request.Orchestrators.Length
            && (state.Request.MemoryBinding == default || state.Request.MemoryBinding == state.Binding)
            && (state.Leader.HostId != _selfId || (state.MemorySnapshot is not null && state.MemoryGeneration > 0)));

    /// <summary>Prevents peer checkpoints from creating or replacing local bot work.</summary>
    /// <param name="state">Incoming task checkpoint.</param>
    /// <returns>Whether the peer can transfer the checkpoint.</returns>
    private bool AcceptsCheckpoint(TaskState state) =>
        state.Request.BotId == Guid.Empty && state.Request.ExternalClient == Guid.Empty && !IsBotTask(state.Request.TaskId) && AcceptsMemory(state);

    /// <summary>Requires fresh policy evaluation for every bot run.</summary>
    /// <param name="request">Proposed task.</param>
    /// <exception cref="InvalidOperationException">A normal task tries to reuse a bot.</exception>
    private void RequireNormalContinuation(TaskRequest request)
    {
        RequireExternalContinuation(request);
        if (IsBotTask(request.PreviousId) || IsBotTask(request.BranchSourceId) || (request.BotId == Guid.Empty && IsBotTask(request.TaskId)))
        {
            throw new InvalidOperationException("Start bot runs through their approved bot policy.");
        }
    }

    /// <summary>Reuses the preceding conversation only within the same Master and project.</summary>
    /// <param name="state">The new turn.</param>
    private void ContinueMemory(TaskState state)
    {
        var request = state.Request;
        if (!_tasks.TryGetValue(request.PreviousId, out var previous))
        {
            return;
        }

        var prior = previous.State.Request;
        if (!IsSameConversation(state, previous.State))
        {
            return;
        }

        if (request.SharedMemory && previous.State.IsFinished)
        {
            state.MemoryId = previous.State.MemoryId;
            state.MemoryGeneration = previous.State.MemoryGeneration;
        }

        if ((request.SharedMemory, request.AllowCloudMemory) != (prior.SharedMemory, prior.AllowCloudMemory))
        {
            state.Session = string.Empty;
        }
    }

    /// <summary>Binds a peer checkpoint to the master who introduced its connection.</summary>
    /// <param name="state">The received task.</param>
    /// <param name="master">The locally mapped master hash.</param>
    /// <returns>Whether the binding agrees with local state.</returns>
    private bool SetMemoryMaster(TaskState state, string master)
    {
        var id = state.Request.TaskId;
        var known = _store.LoadTaskMaster(id);
        if (_tasks.TryGetValue(id, out var task))
        {
            known = task.State.MemoryMaster;
        }
        else if (_standbys.TryGetValue(id, out var standby))
        {
            known = standby.State.MemoryMaster;
        }

        if (state.Request.SharedMemory && (master.Length == 0 || (known.Length > 0 && !SameMaster(master, known))))
        {
            return false;
        }

        state.MemoryMaster = master;
        return true;
    }

    /// <summary>Verifies a shared checkpoint came from its leader or verified predecessor.</summary>
    /// <param name="state">The received checkpoint.</param>
    /// <param name="host">The authenticated peer.</param>
    /// <returns>Whether the sender is authorized for this state.</returns>
    private bool IsMemorySender(TaskState state, Guid host)
    {
        if (!state.Request.SharedMemory)
        {
            return true;
        }

        if (host == Guid.Empty)
        {
            return false;
        }

        if (state.MemorySnapshot is null)
        {
            return state.Leader.HostId == host;
        }

        var previous = _standbys.GetValueOrDefault(state.Request.TaskId)?.State;
        if (previous is null && _tasks.TryGetValue(state.Request.TaskId, out var task))
        {
            previous = task.State;
        }

        return previous is null
            ? _store.MatchesStandby(state, host)
            : previous.Leader.HostId == host && state.MemoryGeneration == previous.MemoryGeneration + 1 && state.ContinuesMemory(previous);
    }

    /// <summary>Binds the task to the one serialised authority for its local generation.</summary>
    /// <param name="state">The task to start or resume.</param>
    /// <exception cref="IOException">A transfer would overwrite an existing store.</exception>
    private void BindMemory(TaskState state)
    {
        if (!state.Request.SharedMemory || state.Active < 0 || state.Leader.HostId != _selfId)
        {
            return;
        }

        if (state.MemoryId == Guid.Empty)
        {
            state.MemoryId = Guid.NewGuid();
        }

        var key = (state.MemoryId, state.MemoryGeneration);
        ref var memory = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_memory, key, out _);
        memory ??= new(_store.Folder, state.Binding, _timeProvider);
        state.Request = state.Request with { MemoryBinding = state.Binding };
        if (memory.Binding != state.Binding)
        {
            throw new IOException("The shared memory binding conflicts with this task's scope.");
        }

        if (state.MemorySnapshot is { } snapshot)
        {
            memory.Restore(snapshot.ToArray());
            state.MemorySnapshot = null;
            _store.SaveTask(state.Request.TaskId, JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState));
        }

        state.Memory = memory;
    }

    /// <summary>Remembers a task and forgets the oldest finished one when there are too many.</summary>
    /// <param name="state">The state to start from.</param>
    /// <returns>The task.</returns>
    private ActiveTask Add(TaskState state)
    {
        if (state.Request.BotId != Guid.Empty || state.Request.ExternalClient != Guid.Empty)
        {
            _botOwners[state.Request.TaskId] = state.MemoryMaster;
        }

        if (state.MemoryMaster.Length > 0)
        {
            _store.SaveTaskMaster(state.Request.TaskId, state.MemoryMaster);
        }

        BindMemory(state);
        for (var index = 0; _tasks.Count > MaxFinished && index < _tasks.Count; index++)
        {
            var oldest = _tasks.GetAt(index).Value;
            if (!oldest.IsDone || oldest.State.MemorySnapshot is not null)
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
            finally
            {
                if (task.State.Memory is { } memory)
                {
                    await memory.IdleAsync().ConfigureAwait(false);
                }
            }

            Announce();
            GoOn(task);
        });
    }

    /// <summary>Starts what comes next once a task is done. This needs no master.</summary>
    /// <param name="task">The task.</param>
    private void GoOn(ActiveTask task)
    {
        if (task.State.Request.BotId != Guid.Empty || task.State.Request.ExternalClient != Guid.Empty)
        {
            return;
        }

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
        using (task.State.EnterMemoryScope())
        {
            SaveLocal(task);
        }

        SendSaved(task);
    }

    /// <summary>Persists one checkpoint while local consent is stable.</summary>
    /// <param name="task">The local task.</param>
    private void SaveLocal(ActiveTask task)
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
        catch (IOException exception) when (!state.Request.SharedMemory)
        {
            // A full disk must not end the task. It only would not survive a restart now.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }
    }

    /// <summary>Forwards the saved checkpoint to eligible peers.</summary>
    /// <param name="task">The local task.</param>
    private void SendSaved(ActiveTask task)
    {
        var state = task.State;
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
        if (task.State.Request.BotId != Guid.Empty || task.State.Request.ExternalClient != Guid.Empty || host is null || host.Member.HostId == _selfId || !CanSend(task.State, host))
        {
            return;
        }

        new ProjectPolicies(_store.Folder).RequireSupported(task.State.Request.Project?.Id ?? Guid.Empty, task.State.ProjectFolder);
        var content = task.Checkpoint;
        if (content.Length is > 0 and < ProtocolLimits.MaxPayload)
        {
            _ = host.SendCheckpoint(content);
        }
    }

    /// <summary>Restricts outgoing transfers to their designated successor.</summary>
    /// <param name="state">The local checkpoint.</param>
    /// <param name="host">The peer requesting it.</param>
    /// <returns>Whether the peer may receive this checkpoint.</returns>
    private bool CanSend(TaskState state, PeerHost host) =>
        !state.Request.SharedMemory || (_grid.OwnsConnection(state.MemoryMaster, host.Member)
            && (state.Leader.HostId == _selfId || host.Member.HostId == state.Leader.HostId));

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
    /// <param name="host">The peer reporting ownership.</param>
    /// <returns>Whether it is.</returns>
    private bool IsBehind(TaskState state, int epoch, PeerHost host) =>
        state.Request.BotId == Guid.Empty && (!state.Request.SharedMemory || (state.MemorySnapshot is not null && host.Member.HostId == state.Leader.HostId))
        && (epoch > state.Epoch || (epoch == state.Epoch && (state.Active < 0 || state.Leader.HostId != _selfId)));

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
                if (other is not null && IsBehind(task.State, other.Epoch, host))
                {
                    task.Stop(TaskEnd.TakenOver);
                    task.Keep([]);
                    task.State.MemorySnapshot = null;
                    _store.DeleteTask(task.State.Request.TaskId);
                }
                else if (isFirst && (!task.IsDone || task.State.MemorySnapshot is not null) && Array.Exists(task.State.Request.Orchestrators, item => item.HostId == host.Member.HostId))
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
                if (standby.State.IsPaused)
                {
                    continue;
                }

                // Silence cannot establish exclusive ownership or recover the last acknowledged write.
                if (standby.State.Request.SharedMemory)
                {
                    continue;
                }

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
            if (hostId == state.Leader.HostId || !state.CanLead(orchestrators[index]) || !TaskRunner.CanStartLeader(orchestrators[index], _timeProvider.GetUtcNow()))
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
