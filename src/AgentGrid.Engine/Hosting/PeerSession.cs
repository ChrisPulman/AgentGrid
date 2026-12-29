// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Updates;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;

namespace AgentGrid.Engine.Hosting;

/// <summary>Serves one connected master or host.</summary>
/// <param name="node">The parts of this host.</param>
/// <param name="access">What the peer may do.</param>
/// <param name="linkId">What stays the same when the peer connects again.</param>
/// <param name="reader">Reads the peer's messages.</param>
/// <param name="sender">Sends messages to the peer.</param>
internal sealed class PeerSession(
    NodeServices node,
    PeerAccess access,
    Guid linkId,
    FrameReader reader,
    FrameSender sender)
{
    /// <summary>The smallest change of the processor load that is worth a message, in percent.</summary>
    private const double LoadStep = 10;

    /// <summary>The smallest change of the free memory that is worth a message, as a part of all memory.</summary>
    private const int MemoryStep = 50;

    /// <summary>The load the peer knows.</summary>
    private NodeStatus _known;

    /// <summary>Serves the peer until it leaves.</summary>
    /// <param name="ending">Ends the session.</param>
    /// <returns>A task that ends with the session.</returns>
    internal async Task RunAsync(CancellationTokenSource ending)
    {
        var sending = sender.RunAsync(ending.Token);
        var beating = BeatAsync(ending.Token);

        using var subscriptions = Subscribe();
        try
        {
            while (await reader.ReadAsync(ending.Token).ConfigureAwait(false))
            {
                Dispatch(ending.Token);
            }
        }
        finally
        {
            node.Scheduler.Detach(sender);
            node.Orchestrator.Detach(sender);
            await ending.CancelAsync().ConfigureAwait(false);
            await sending.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await beating.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>Reads a message that is sent as JSON.</summary>
    /// <typeparam name="T">The kind of content.</typeparam>
    /// <param name="payload">The message.</param>
    /// <param name="type">How to read it.</param>
    /// <returns>The content.</returns>
    /// <exception cref="InvalidDataException">The message is damaged.</exception>
    private static T ReadJson<T>(ReadOnlySpan<byte> payload, JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(payload, type) ?? throw new InvalidDataException("The message is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The message is damaged.", exception);
        }
    }

    /// <summary>Tells the peer what it may know, now and whenever that changes.</summary>
    /// <returns>What ends it.</returns>
    private MultipleDisposable Subscribe()
    {
        var subscriptions = new MultipleDisposable();
        if (access.Role == PeerRole.Master)
        {
            // This comes before the runs, so that a master knows who starts what is due.
            subscriptions.Add(node.Schedule.Changes.Subscribe(_ => SendAgenda()));
        }

        if (access.Role != PeerRole.Updater)
        {
            // The list of runs comes first, so that a peer knows what it can attach to.
            subscriptions.Add(node.Orchestrator.Changes.Subscribe(_ => sender.Send(MessageKind.Runs, node.ListRuns(access), WireCodec.WriteRuns)));
            subscriptions.Add(node.Addresses.Subscribe(value => sender.Send(MessageKind.Addresses, value, WireCodec.WriteAddresses)));
            subscriptions.Add(node.Limits.Current.Subscribe(value => sender.Send(MessageKind.Limits, value, WireCodec.WriteLimits)));
            subscriptions.Add(node.Catalog.Installations.Subscribe(value => sender.Send(MessageKind.Catalog, value, WireCodec.WriteCatalog)));
            subscriptions.Add(node.Scheduler.Status.Subscribe(OnStatus));
        }

        if (access.Role != PeerRole.Host)
        {
            subscriptions.Add(node.Updates.Status.Subscribe(SendUpdate));
        }

        return subscriptions;
    }

    /// <summary>Tells a master the scheduled tasks that this host starts for it.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void SendAgenda() => sender.Send(
        MessageKind.Agenda,
        JsonSerializer.SerializeToUtf8Bytes(node.Schedule.List(access.Hash), ControlJsonContext.Default.ScheduledTaskArray),
        static (buffer, bytes) => buffer.WriteRaw(bytes));

    /// <summary>Tells a master how far the update of this host is.</summary>
    /// <param name="status">How far it is.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void SendUpdate(UpdateStatus status) => sender.Send(MessageKind.Update, status, WireCodec.WriteUpdate);

    /// <summary>Sends the load now and then, which also shows that this side is still there.</summary>
    /// <param name="cancellationToken">Ends with the session.</param>
    /// <returns>A task that ends with the session.</returns>
    private async Task BeatAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(ProtocolLimits.Heartbeat);
        while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
        {
            if (access.Role == PeerRole.Updater)
            {
                SendUpdate(node.Updates.Status.Value);
            }
            else
            {
                SendStatus(node.Scheduler.Status.Value);
            }
        }
    }

    /// <summary>Sends the load at once when it matters to the peer. Small changes wait for the next regular message.</summary>
    /// <param name="status">The load.</param>
    private void OnStatus(NodeStatus status)
    {
        var known = _known;
        if (status.TotalMemory != known.TotalMemory
            || (status.Running, status.Queued, status.Capacity, status.Pressure, status.MaxAgents) != (known.Running, known.Queued, known.Capacity, known.Pressure, known.MaxAgents)
            || Math.Abs(status.CpuPercent - known.CpuPercent) >= LoadStep
            || Math.Abs(status.AvailableMemory - known.AvailableMemory) >= status.TotalMemory / MemoryStep)
        {
            SendStatus(status);
        }
    }

    /// <summary>Sends the load.</summary>
    /// <param name="status">The load.</param>
    private void SendStatus(in NodeStatus status)
    {
        _known = status;
        sender.Send(MessageKind.Status, status, static (buffer, value) => WireCodec.WriteStatus(buffer, value));
    }

    /// <summary>Handles one message.</summary>
    /// <param name="cancellationToken">Stops work that a message starts.</param>
    private void Dispatch(CancellationToken cancellationToken)
    {
        // The other messages of a newer master may have another form.
        switch (reader.Kind)
        {
            case not MessageKind.Call when access.Role == PeerRole.Updater:
                break;

            case MessageKind.StartRun:
                {
                    var request = WireCodec.ReadRequest(reader.Payload);
                    if (node.AllowsRun(access, request.RunId) && node.AllowsRun(access, request.TaskId))
                    {
                        node.Scheduler.Submit(node.Complete(access, request), sender, access.Hash, node.DeviceOwner(access, request.TaskId));
                    }

                    break;
                }

            case MessageKind.CancelRun or MessageKind.ForgetRun or MessageKind.AttachRun or MessageKind.ResolveApproval or MessageKind.PauseRun or MessageKind.ResumeRun:
                {
                    DispatchRun(new(reader.Payload));
                    break;
                }

            case MessageKind.Call:
                {
                    node.Calls.Handle(access, linkId, new(reader.Payload), sender);
                    break;
                }

            case MessageKind.Confirm:
                {
                    sender.Send(MessageKind.Confirmed, new WireReader(reader.Payload).ReadVarint(), static (buffer, number) => buffer.WriteVarint(number));
                    break;
                }

            case MessageKind.Checkpoint when access.Role == PeerRole.Host:
                {
                    var state = ReadJson(reader.Payload, EngineJsonContext.Default.TaskState);
                    state.Request = node.Complete(access, state.Request);
                    var (master, host) = node.Grid.FindMemoryPeer(access.Hash);
                    node.Orchestrator.Receive(state, master, host);
                    break;
                }

            default:
                {
                    DispatchMaster(cancellationToken);
                    break;
                }
        }
    }

    /// <summary>Handles a message that only a master may send.</summary>
    /// <param name="cancellationToken">Stops work that a message starts.</param>
    private void DispatchMaster(CancellationToken cancellationToken)
    {
        if (access.Role != PeerRole.Master)
        {
            return;
        }

        switch (reader.Kind)
        {
            case MessageKind.StartTask:
                {
                    node.Orchestrator.Start(node.Complete(access, ReadJson(reader.Payload, ControlJsonContext.Default.TaskRequest)), sender, access.Hash);
                    break;
                }

            case MessageKind.SetTaskBudget:
                {
                    var budget = ReadJson(reader.Payload, ControlJsonContext.Default.TaskBudgetChange);
                    if (node.AllowsRun(access, budget.TaskId))
                    {
                        node.Orchestrator.SetBudget(budget);
                    }

                    break;
                }

            case MessageKind.SetAgenda:
                {
                    node.Schedule.Set(access.Hash, node.Complete(access, ReadJson(reader.Payload, ControlJsonContext.Default.Agenda)));
                    break;
                }

            case MessageKind.SetQueue:
                {
                    var queue = ReadJson(reader.Payload, ControlJsonContext.Default.TaskQueue);
                    ApplyQueue(queue);
                    break;
                }

            case MessageKind.SetGrid:
                {
                    node.Grid.Set(access.Hash, ReadJson(reader.Payload, ControlJsonContext.Default.GridMemberArray));
                    break;
                }

            case MessageKind.SetLimits:
                {
                    node.Limits.Apply(WireCodec.ReadLimits(reader.Payload), access.IsOwn);
                    break;
                }

            case MessageKind.RefreshCatalog:
                {
                    var message = new WireReader(reader.Payload);
                    if (message.HasMore)
                    {
                        node.Catalog.UseAgain(message.ReadString());
                    }

                    _ = node.Catalog.FindAsync(cancellationToken);
                    break;
                }

            default:
                break;
        }
    }

    /// <summary>Checks task ownership and workspace scope before changing follow-up work.</summary>
    /// <param name="queue">Requested continuation.</param>
    private void ApplyQueue(TaskQueue queue)
    {
        if (!node.AllowsRun(access, queue.TaskId) || node.Orchestrator.IsBotTask(queue.TaskId))
        {
            return;
        }

        if (node.Orchestrator.Find(queue.TaskId) is { } existing)
        {
            node.RequireTaskPaths(access, existing.State.Request);
        }

        node.Orchestrator.SetQueue(queue.TaskId, queue.Tasks);
    }

    /// <summary>Directs a pause command to either a leader or a worker.</summary>
    /// <param name="id">The task or run.</param>
    private void DispatchPause(Guid id)
    {
        var paused = reader.Kind == MessageKind.PauseRun;
        if (node.Orchestrator.Find(id) is { } task)
        {
            task.State.Pause.Set(paused);
            return;
        }

        node.Scheduler.SetPaused(id, paused);
    }

    /// <summary>Handles a message about a run or task.</summary>
    /// <param name="message">The message.</param>
    private void DispatchRun(WireReader message)
    {
        var id = message.ReadGuid();
        if (!node.AllowsRun(access, id))
        {
            return;
        }

        var task = node.Orchestrator.Find(id);
        var log = task?.Log ?? node.Scheduler.Find(id)?.Log;
        switch (reader.Kind)
        {
            case MessageKind.PauseRun or MessageKind.ResumeRun:
                {
                    DispatchPause(id);
                    break;
                }

            case MessageKind.CancelRun:
                {
                    task?.Stop(Orchestration.TaskEnd.Cancelled);
                    node.Scheduler.Cancel(id);
                    break;
                }

            case MessageKind.ForgetRun:
                {
                    node.Orchestrator.Forget(id);
                    node.Scheduler.Forget(id);
                    break;
                }

            case MessageKind.AttachRun:
                {
                    log?.Attach(sender, message.ReadVarint());
                    node.Scheduler.Find(id)?.AttachMemory(access.Hash, sender);
                    break;
                }

            case MessageKind.ResolveApproval:
                {
                    ResolveApproval(id, log, ref message);
                    break;
                }

            default:
                break;
        }
    }

    /// <summary>Routes private responses separately from logged approvals.</summary>
    /// <param name="id">The run or task identifier.</param>
    /// <param name="log">The public run log.</param>
    /// <param name="message">The response payload.</param>
    private void ResolveApproval(Guid id, Runs.RunLog? log, ref WireReader message)
    {
        var number = message.ReadNumber();
        var answer = WireCodec.ReadAnswer(ref message);
        if (number == 0)
        {
            node.Orchestrator.Tell(id, answer.GetText(0), WireCodec.ReadSteeringFiles(ref message));
            return;
        }

        if (node.Scheduler.Find(id)?.ResolveMemory(access.Hash, sender, number, answer) != true)
        {
            log?.Resolve(number, answer);
        }
    }
}
