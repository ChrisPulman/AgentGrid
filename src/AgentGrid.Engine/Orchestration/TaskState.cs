// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Runs;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Holds everything another orchestrator needs to continue a task.</summary>
internal sealed class TaskState
{
    /// <summary>Coordinates local consent, checkpoint persistence and leadership changes.</summary>
    private readonly Lock _memoryGate = new();

    /// <summary>What the user wants done after this task.</summary>
    private QueuedTask[] _queue = [];

    /// <summary>The files received while working.</summary>
    private Attachment[] _steeringAttachments = [];

    /// <summary>Gets the durable cumulative reports keyed by physical run identity.</summary>
    public List<TaskUsageEntry> Usage
    {
        get;
        init => field = value ?? [];
    } = [];

    /// <summary>Gets or sets the reason for an enforced budget hold.</summary>
    public string BudgetPause { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the warning has been recorded.</summary>
    public bool BudgetWarned { get; set; }

    /// <summary>Gets or sets the task.</summary>
    public required TaskRequest Request { get; set; }

    /// <summary>Gets or sets the owning Master's concrete choice for subsequent turns.</summary>
    public TaskDevice? ConfirmedDevice { get; set; }

    /// <summary>Gets the device for a new provider run without changing the original request.</summary>
    [JsonIgnore]
    public TaskDevice? EffectiveDevice => ConfirmedDevice ?? Request.Device;

    /// <summary>Gets or sets how often the task has changed hands.</summary>
    public int Epoch { get; set; }

    /// <summary>Gets or sets the opaque memory identity allocated by the original leader.</summary>
    public Guid MemoryId { get; set; }

    /// <summary>Gets or sets the generation of the last completed ownership change.</summary>
    public int MemoryGeneration { get; set; }

    /// <summary>Gets the last observed provider routes, including after the task releases its peer links.</summary>
    public MemoryModes MemoryModes { get; init => field = value ?? new(); } = new();

    /// <summary>Gets or sets the sealed store sent only to the designated successor.</summary>
    public ReadOnlyMemory<byte>? MemorySnapshot { get; set; }

    /// <summary>Gets or sets the current node's private authority, which never travels with a checkpoint.</summary>
    [JsonIgnore]
    public TaskMemory? Memory { get; set; }

    /// <summary>Gets or sets the locally authenticated master; never included in peer checkpoints.</summary>
    [JsonIgnore]
    public string MemoryMaster { get; set; } = string.Empty;

    /// <summary>Gets or sets which of the orchestrators leads the task.</summary>
    public int Active { get; set; }

    /// <summary>Gets or sets a value indicating whether the task has ended.</summary>
    public bool IsFinished { get; set; }

    /// <summary>Gets the pause and resume signals for the current leader.</summary>
    [JsonIgnore]
    public TaskPause Pause { get; } = new();

    /// <summary>Gets whether the user put the task on hold, including after a restart or handover.</summary>
    public bool IsPaused
    {
        get => Pause.Requested.IsCompleted;
        init => Pause.Set(value);
    }

    /// <summary>Gets or sets how the task ended.</summary>
    public PhaseChange End { get; set; }

    /// <summary>Gets or sets the answer of a finished task. Only its own host keeps it.</summary>
    public string Result { get; set; } = string.Empty;

    /// <summary>Gets or sets the bounded public steering text already read by the current leader.</summary>
    public string SteeringHistory { get; set; } = string.Empty;

    /// <summary>Gets or sets bounded public leader output for a fresh account or provider.</summary>
    public string LeaderHistory { get; set; } = string.Empty;

    /// <summary>Gets or sets recovery context independently of the master's retained original transcript.</summary>
    public string CheckpointConversation { get; set; } = string.Empty;

    /// <summary>Gets or sets whether recovery context exceeded the checkpoint limit.</summary>
    public bool CheckpointContextExceeded { get; set; }

    /// <summary>Gets or sets the leader's conversation, or an empty string.</summary>
    public string Session { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the leader's conversation contains the task.</summary>
    public bool IsBriefed { get; set; }

    /// <summary>Gets or sets how often work was handed out.</summary>
    public int Rounds { get; set; }

    /// <summary>Gets or sets how often the leader was told to go on with a goal.</summary>
    public int Turns { get; set; }

    /// <summary>Gets or sets something the leader must know next, or an empty string.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>Gets or sets what the orchestrators have taken so far. The next one adds to it.</summary>
    public RunTotals Totals { get; set; }

    /// <summary>Gets the sub-tasks in the order they were planned.</summary>
    public List<SubTaskState> SubTasks { get; init; } = [];

    /// <summary>Gets the questions that the user has not answered yet.</summary>
    public List<AgentQuestion> Questions
    {
        get;

        // A task of an older version has none.
        init => field = value ?? [];
    } = [];

    /// <summary>Gets what the user wants done after this task. The next orchestrator gets it together with the task.</summary>
    public QueuedTask[] Queue
    {
        get => _queue;
        init => _queue = value ?? [];
    }

    /// <summary>Gets or sets a value indicating whether another task goes on with this conversation.</summary>
    public bool IsFollowed { get; set; }

    /// <summary>Gets the messages of the user that the leader has not read.</summary>
    [JsonIgnore]
    public UserMessages Messages { get; } = new();

    /// <summary>Gets the files received while working, kept for later turns and restarts.</summary>
    public Attachment[] SteeringAttachments
    {
        get => _steeringAttachments;
        init => _steeringAttachments = value ?? [];
    }

    /// <summary>Gets the messages of the user that wait, so that they survive a restart.</summary>
    public string[] WaitingMessages
    {
        get => Messages.Waiting;
        init => Messages.Restore(value ?? []);
    }

    /// <summary>Gets the node that leads now.</summary>
    [JsonIgnore]
    public NodeProfile Leader => Request.Orchestrators[Active];

    /// <summary>Gets the folder of the project on the orchestrator's host, or an empty string.</summary>
    [JsonIgnore]
    public string ProjectFolder => Request.Project?.FindFolder(Leader.HostId) ?? string.Empty;

    /// <summary>Gets the authority for this physical dispatch without accepting identifiers from the Master.</summary>
    internal MemoryBinding Binding => Request.SharedMemory ? new(MemoryId, Leader.HostId, MemoryGeneration, Request.Project?.Id ?? Guid.Empty) : default;

    /// <summary>Changes what the user wants done after this task.</summary>
    /// <param name="queue">The queued tasks.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void SetQueue(QueuedTask[] queue) => _queue = queue;

    /// <summary>Bounds recovery context without changing the original conversation retained by the master.</summary>
    /// <param name="text">A complete turn request or answer.</param>
    internal void RememberCheckpointText(string text)
    {
        const int MaxContext = 64 * 1024;
        if (CheckpointContextExceeded || (long)CheckpointConversation.Length + text.Length > MaxContext)
        {
            CheckpointContextExceeded = true;
            return;
        }

        CheckpointConversation += text;
    }

    /// <summary>Keeps the files of a steering message for the next turn and after a restart.</summary>
    /// <param name="files">The files.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void AddSteeringFiles(Attachment[] files) => _steeringAttachments = [.. _steeringAttachments, .. files];

    /// <summary>Keeps user steering for a fresh leader without copying private agent prompts.</summary>
    /// <param name="messages">User text consumed by the current turn.</param>
    internal void RememberSteering(string[] messages)
    {
        foreach (var message in messages)
        {
            SteeringHistory = ConversationContext.LimitHistory($"{SteeringHistory}\nUser: {ConversationContext.SafeHistory(message)}");
        }
    }

    /// <summary>Retains public output, including partial answers from an exhausted account.</summary>
    /// <param name="answer">The public answer channel only.</param>
    internal void RememberLeaderAnswer(string answer)
    {
        if (answer.Length > 0)
        {
            LeaderHistory = ConversationContext.LimitHistory($"{LeaderHistory}\nLeader: {ConversationContext.Progress(answer)}");
        }
    }

    /// <summary>Serializes local consent and checkpoint publication.</summary>
    /// <returns>The lock scope.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Lock.Scope EnterMemoryScope() => _memoryGate.EnterScope();

    /// <summary>Creates the task that is next in the queue. It goes on with the conversation of this one.</summary>
    /// <returns>The task, or <see langword="null"/> when this one was not completed, is followed already or nothing waits.</returns>
    internal TaskState? CreateNext()
    {
        if (!IsFinished || End.Phase != RunPhase.Completed || IsFollowed || Request.ExternalClient != Guid.Empty || Queue is not [var next, .. var rest])
        {
            return null;
        }

        var binding = next.SharedMemory ? Binding : default;
        var session = (next.SharedMemory, next.AllowCloudMemory) == (Request.SharedMemory, Request.AllowCloudMemory) ? Session : string.Empty;
        var history = session.Length > 0 ? string.Empty : CreateQueuedHistory();
        var request = Request with
        {
            TaskId = Guid.NewGuid(),
            Prompt = next.Prompt,
            Device = next.Device,
            ProviderCommand = string.Empty,
            SessionId = session,
            History = history,
            Attachments = next.Files,
            IsGoal = next.IsGoal,
            Budget = next.Budget,
            MemoryBinding = binding,
            SharedMemory = next.SharedMemory,
            AllowCloudMemory = next.AllowCloudMemory,
            Tools = next.Tools,
            PreviousId = Request.TaskId,
            OrderId = next.Id,
        };
        (IsFollowed, _queue) = (true, []);
        return new() { Request = request, Active = Active, Session = session, Queue = rest, MemoryId = binding.Id, MemoryGeneration = binding.Generation, MemoryMaster = MemoryMaster };
    }

    /// <summary>Finds the folder a node works in: the project if its host has it, or the node's own folder.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The folder.</returns>
    internal string FindFolder(NodeProfile node) => Request.Project?.FindFolder(node.HostId) is { Length: > 0 } folder ? folder : node.WorkingDirectory;

    /// <summary>Checks whether a node can be the orchestrator. It needs the project on its host.</summary>
    /// <param name="node">The node.</param>
    /// <returns>Whether it can.</returns>
    internal bool CanLead(NodeProfile node) => Request.Project is not { } project || project.FindFolder(node.HostId).Length > 0;

    /// <summary>Rejects changed identities, regressed generations and unsealed ownership changes.</summary>
    /// <param name="previous">The last accepted checkpoint for this task.</param>
    /// <returns>Whether the memory binding can advance the checkpoint.</returns>
    internal bool ContinuesMemory(TaskState previous) =>
        Request.SharedMemory == previous.Request.SharedMemory
        && (!Request.SharedMemory || (MemoryId == previous.MemoryId
            && Request.MasterHostId == previous.Request.MasterHostId
            && Request.Project?.Id == previous.Request.Project?.Id
            && MemoryGeneration >= previous.MemoryGeneration
            && (Leader.HostId == previous.Leader.HostId || MemoryGeneration > previous.MemoryGeneration)));

    /// <summary>Checks whether a checkpoint conflicts with the latest known task state.</summary>
    /// <param name="previous">The last accepted checkpoint.</param>
    /// <returns>Whether this checkpoint must be rejected.</returns>
    internal bool IsStaleComparedTo(TaskState previous) => Epoch < previous.Epoch || !ContinuesMemory(previous);

    /// <summary>Checks whether an incoming task can replace a locally executing checkpoint.</summary>
    /// <param name="previous">The current local checkpoint.</param>
    /// <returns>Whether the incoming checkpoint advances the epoch and preserves memory authority.</returns>
    internal bool CanReplace(TaskState previous) => Epoch > previous.Epoch && ContinuesMemory(previous);

    /// <summary>Gives the task to another orchestrator.</summary>
    /// <param name="orchestrator">Which orchestrator.</param>
    internal void SwitchTo(int orchestrator)
    {
        Active = orchestrator;
        Request = Request with { MemoryBinding = Binding, ProviderCommand = string.Empty };
        Session = string.Empty;
        IsBriefed = false;
    }

    /// <summary>Finds a sub-task of the newest plan first.</summary>
    /// <param name="id">The orchestrator's name for it.</param>
    /// <returns>The sub-task, or <see langword="null"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal SubTaskState? Find(string id) => SubTasks.FindLast(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>Lists the workers. The leader comes last, because it only helps when no other node can.</summary>
    /// <returns>The workers.</returns>
    internal List<NodeProfile> ListWorkers()
    {
        var workers = new List<NodeProfile>(Request.Workers.Length + 1);
        foreach (var worker in Request.Workers)
        {
            if (!worker.IsSameNode(Leader))
            {
                workers.Add(worker);
            }
        }

        workers.Add(Leader);
        return workers;
    }

    /// <summary>Builds a screened portable fallback from public messages only.</summary>
    /// <returns>The bounded text for a fresh provider.</returns>
    private string CreateQueuedHistory()
    {
        var previous = ConversationContext.SafeHistory(Request.History);
        var prompt = ConversationContext.SafeHistory(Request.Prompt);
        var result = ConversationContext.SafeHistory(Result);
        return ConversationContext.LimitHistory($"{previous}\nUser: {prompt}{SteeringHistory}\n\nAnswer: {result}");
    }
}
