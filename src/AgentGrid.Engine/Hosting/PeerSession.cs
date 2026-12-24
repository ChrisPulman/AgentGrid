// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using AgentGrid.Core;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Settings;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Disposables;

namespace AgentGrid.Engine.Hosting;

/// <summary>Serves one connected master or host.</summary>
/// <param name="node">The parts of this host.</param>
/// <param name="access">What the peer may do.</param>
/// <param name="reader">Reads the peer's messages.</param>
/// <param name="sender">Sends messages to the peer.</param>
internal sealed class PeerSession(
    NodeServices node,
    PeerAccess access,
    FrameReader reader,
    FrameSender sender)
{
    /// <summary>Serves the peer until it leaves.</summary>
    /// <param name="cancellationToken">Ends the session.</param>
    /// <returns>A task that ends with the session.</returns>
    internal async Task RunAsync(CancellationToken cancellationToken)
    {
        // The list of runs comes first, so that a peer knows what it can attach to.
        using var subscriptions = new MultipleDisposable(
            node.Orchestrator.Changes.Subscribe(_ => sender.Send(MessageKind.Runs, node.ListRuns(), WireCodec.WriteRuns)),
            node.Limits.Current.Subscribe(value => sender.Send(MessageKind.Limits, value, WireCodec.WriteLimits)),
            node.Catalog.Installations.Subscribe(value => sender.Send(MessageKind.Catalog, value, WireCodec.WriteCatalog)),
            node.Scheduler.Status.Subscribe(value => sender.Send(MessageKind.Status, value, static (buffer, status) => WireCodec.WriteStatus(buffer, status))));
        try
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                Dispatch(cancellationToken);
            }
        }
        finally
        {
            node.Scheduler.Detach(sender);
            node.Orchestrator.Detach(sender);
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

    /// <summary>Handles one message.</summary>
    /// <param name="cancellationToken">Stops work that a message starts.</param>
    private void Dispatch(CancellationToken cancellationToken)
    {
        switch (reader.Kind)
        {
            case MessageKind.StartRun:
                {
                    node.Scheduler.Submit(node.Complete(WireCodec.ReadRequest(reader.Payload)), sender);
                    break;
                }

            case MessageKind.CancelRun or MessageKind.ForgetRun or MessageKind.AttachRun or MessageKind.ResolveApproval:
                {
                    DispatchRun(new(reader.Payload));
                    break;
                }

            case MessageKind.Call:
                {
                    node.Calls.Handle(access.Role, new(reader.Payload), sender);
                    break;
                }

            case MessageKind.Checkpoint when access.Role == PeerRole.Host:
                {
                    node.Orchestrator.Receive(ReadJson(reader.Payload, EngineJsonContext.Default.TaskState));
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
                    node.Orchestrator.Start(ReadJson(reader.Payload, ControlJsonContext.Default.TaskRequest), sender);
                    break;
                }

            case MessageKind.SetGrid:
                {
                    node.Grid.Set(access.Hash, ReadJson(reader.Payload, ControlJsonContext.Default.GridMemberArray));
                    break;
                }

            case MessageKind.SetLimits:
                {
                    node.Limits.Apply(WireCodec.ReadLimits(reader.Payload));
                    break;
                }

            case MessageKind.RefreshCatalog:
                {
                    _ = node.Catalog.RefreshAsync(cancellationToken);
                    break;
                }

            default:
                break;
        }
    }

    /// <summary>Handles a message about a run or task.</summary>
    /// <param name="message">The message.</param>
    private void DispatchRun(WireReader message)
    {
        var id = message.ReadGuid();
        var task = node.Orchestrator.Find(id);
        var log = task?.Log ?? node.Scheduler.Find(id)?.Log;
        switch (reader.Kind)
        {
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
                    break;
                }

            case MessageKind.ResolveApproval:
                {
                    log?.Resolve(message.ReadNumber(), message.ReadBoolean());
                    break;
                }

            default:
                break;
        }
    }
}
