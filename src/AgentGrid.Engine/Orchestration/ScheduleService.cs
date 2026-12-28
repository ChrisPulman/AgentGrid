// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives.Signals;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Starts the scheduled tasks that masters gave to this host, also while no master is connected.</summary>
/// <param name="store">The node's folder.</param>
/// <param name="selfId">This host.</param>
/// <param name="start">Starts a task.</param>
/// <param name="isReady">Checks whether an agent of this host can work now, or tells <see langword="null"/> while it still looks for its agents.</param>
/// <param name="isTrusted">Checks whether a master may still use this host.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class ScheduleService(
    NodeStore store,
    Guid selfId,
    Action<TaskRequest, string> start,
    Func<string, bool?> isReady,
    Func<string, bool> isTrusted,
    TimeProvider timeProvider) : IDisposable
{
    /// <summary>How often to look for tasks that are due.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromSeconds(5);

    /// <summary>Guards the tasks.</summary>
    private readonly Lock _gate = new();

    /// <summary>What each master wants, by its credential.</summary>
    private readonly Dictionary<string, Agenda> _agendas = store.LoadAgendas();

    /// <summary>Changes with the tasks.</summary>
    private readonly StateSignal<int> _changes = new(0);

    /// <summary>Gets a signal that changes with the tasks.</summary>
    public IObservable<int> Changes => _changes;

    /// <inheritdoc/>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _changes.Dispose();

    /// <summary>Takes the tasks of a master. They replace the ones it gave before.</summary>
    /// <param name="master">The master.</param>
    /// <param name="agenda">The tasks.</param>
    internal void Set(string master, Agenda agenda)
    {
        lock (_gate)
        {
            // This host may have started some of them since the master looked.
            var tasks = ScheduledTask.Join(agenda.Tasks, List(master));
            if (tasks.Length > 0)
            {
                _agendas[master] = agenda with { Tasks = tasks };
            }
            else
            {
                _ = _agendas.Remove(master);
            }

            Keep();
        }
    }

    /// <summary>Lists the tasks of a master.</summary>
    /// <param name="master">The master.</param>
    /// <returns>The tasks.</returns>
    internal ScheduledTask[] List(string master)
    {
        lock (_gate)
        {
            return _agendas.TryGetValue(master, out var agenda) ? agenda.Tasks : [];
        }
    }

    /// <summary>Starts what is due, again and again.</summary>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>The work.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_interval, timeProvider);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            Check();
        }
    }

    /// <summary>Starts the tasks that are due. One that was missed starts once.</summary>
    internal void Check()
    {
        var now = timeProvider.GetUtcNow();
        lock (_gate)
        {
            var isChanged = false;
            foreach (var master in (string[])[.. _agendas.Keys])
            {
                var agenda = _agendas[master];
                if (!Array.Exists(agenda.Tasks, task => IsDue(task, now)))
                {
                    continue;
                }

                if (!isTrusted(master))
                {
                    isChanged = _agendas.Remove(master);
                    continue;
                }

                var tasks = Array.ConvertAll(agenda.Tasks, task => IsDue(task, now) ? Run(master, agenda, task, now) : task);
                if (tasks.AsSpan().SequenceEqual(agenda.Tasks))
                {
                    continue;
                }

                _agendas[master] = agenda with { Tasks = tasks };
                isChanged = true;
            }

            if (isChanged)
            {
                Keep();
            }
        }
    }

    /// <summary>Checks whether a task has to start.</summary>
    /// <param name="task">The task.</param>
    /// <param name="now">The time.</param>
    /// <returns>Whether it is due.</returns>
    private static bool IsDue(ScheduledTask task, DateTimeOffset now) => task.IsEnabled && task.Next <= now;

    /// <summary>Starts a task that is due.</summary>
    /// <param name="master">The authenticated owner of the agenda.</param>
    /// <param name="agenda">What the master wants.</param>
    /// <param name="task">The task.</param>
    /// <param name="now">The time.</param>
    /// <returns>The task with its next time, or with the reason why it waits.</returns>
    private ScheduledTask Run(string master, Agenda agenda, ScheduledTask task, DateTimeOffset now)
    {
        var project = Array.Find(agenda.Projects, item => item.Id == task.ProjectId);
        if (project is null && task.ProjectId != Guid.Empty)
        {
            return task with { Problem = "Its project is not on the list any more. Change the task to choose another one." };
        }

        var line = Array.FindAll(agenda.Orchestrators, node => project is null || project.FindFolder(node.HostId).Length > 0);
        var own = Array.FindAll(line, node => node.HostId == selfId);
        if (Array.Exists(own, node => isReady(node.InstallationId) is null))
        {
            // The host has just started. Its agents are ready in a moment.
            return task;
        }

        // Another agent of this host only takes over when the first one has no usage left, which the task finds out itself.
        if (own.Length == 0 || (isReady(own[0].InstallationId) != true && own.Length == line.Length))
        {
            return task with { Problem = "Waits until an orchestrator is ready." };
        }

        // This host always begins. When its first agent cannot lead now, it gives the task to the next host.
        var others = Array.FindAll(line, node => node.HostId != selfId);
        var request = new TaskRequest(Guid.NewGuid(), task.Prompt, [.. own, .. others], agenda.Workers, string.Empty, string.Empty);
        try
        {
            start(request with { MasterHostId = agenda.MasterHostId, Project = project, IsGoal = task.IsGoal, OrderId = task.Id, Budget = task.Budget }, master);
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException or ArgumentException)
        {
            return task with { Problem = error.Message, Next = SchedulePlan.FindNext(task, now, agenda.ReadZone()) };
        }

        return task with { Last = now, Next = SchedulePlan.FindNext(task, now, agenda.ReadZone()), Problem = string.Empty };
    }

    /// <summary>Writes the tasks and tells the masters.</summary>
    private void Keep()
    {
        try
        {
            store.SaveAgendas(_agendas);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A full disk must not stop the tasks. A restart only would not know about the last change.
            System.Diagnostics.Debug.WriteLine(exception.Message);
        }

        _changes.Value++;
    }
}
