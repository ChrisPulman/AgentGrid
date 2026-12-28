// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AgentGrid.Engine.Drivers;

/// <summary>Routes requests only to children reported by the current process.</summary>
/// <param name="process">The provider connection.</param>
internal sealed class NativeChildControls(AgentProcess process)
{
    /// <summary>Distinguishes late child replies from parent replies.</summary>
    private const string Prefix = "agentgrid-child-";

    /// <summary>Active tasks and turns.</summary>
    private readonly ConcurrentDictionary<string, Route> _routes = new(StringComparer.Ordinal);

    /// <summary>Requests awaiting provider confirmation.</summary>
    private readonly ConcurrentDictionary<string, TaskCompletionSource<bool>> _pending = new(StringComparer.Ordinal);

    /// <summary>Registers the capabilities of a local Claude task.</summary>
    /// <param name="task">Provider task identifier.</param>
    /// <param name="acceptsMessages">Whether messaging is advertised.</param>
    /// <returns>The opaque route.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Guid RegisterClaude(string task, bool acceptsMessages) => Register(task, string.Empty, acceptsMessages);

    /// <summary>Registers a Codex turn.</summary>
    /// <param name="thread">The child conversation.</param>
    /// <param name="turn">The current turn.</param>
    /// <param name="canMessage">Whether the provider permits direct input.</param>
    /// <returns>The opaque route.</returns>
    internal Guid RegisterCodex(string thread, string turn, bool canMessage) => turn.Length == 0 ? Guid.Empty : Register(thread, turn, canMessage);

    /// <summary>Invalidates a completed task.</summary>
    /// <param name="task">Provider identifier.</param>
    internal void Remove(string task) => _ = _routes.TryRemove(task, out _);

    /// <summary>Recognises a Claude control reply.</summary>
    /// <param name="response">Response envelope.</param>
    /// <returns>Whether it belongs to a child command.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryClaudeReply(JsonCursor response) =>
        Reply(response[JsonNames.RequestId].GetString(), response[JsonNames.Subtype].Is("success"u8));

    /// <summary>Recognises a Codex control reply.</summary>
    /// <param name="root">JSON-RPC response.</param>
    /// <returns>Whether it belongs to a child command.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool TryCodexReply(JsonCursor root) =>
        Reply(root[JsonNames.Id].GetString(), root[JsonNames.Result].Exists && !root[JsonNames.Error].Exists);

    /// <summary>Sends a single command without retrying an uncertain outcome.</summary>
    /// <param name="route">Opaque route.</param>
    /// <param name="stop">Whether to interrupt the child.</param>
    /// <param name="text">Follow-up text.</param>
    /// <param name="token">Ends the wait.</param>
    /// <returns>An empty string on confirmation, otherwise an explanation.</returns>
    internal async Task<string> SendAsync(Guid route, bool stop, string text, CancellationToken token)
    {
        const int TimeoutSeconds = 10;
        var target = Find(route);
        if (target is null || (stop ? text.Length != 0 : !target.CanMessage || text.Length > 4000 || string.IsNullOrWhiteSpace(text)))
        {
            return "This action is unavailable for that child.";
        }

        var id = Prefix + Guid.NewGuid().ToString("N");
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;
        try
        {
            await process.WriteAsync((target, id, stop, text), Write, token).ConfigureAwait(false);
            return await completion.Task.WaitAsync(TimeSpan.FromSeconds(TimeoutSeconds), token).ConfigureAwait(false)
                ? string.Empty
                : "The provider declined this action.";
        }
        catch (Exception error) when (error is TimeoutException or IOException or InvalidOperationException)
        {
            return "The provider did not confirm this action.";
        }
        finally
        {
            _ = _pending.TryRemove(id, out _);
        }
    }

    /// <summary>Formats a control request for the active provider.</summary>
    /// <param name="writer">Request writer.</param>
    /// <param name="command">Validated command.</param>
    private static void Write(Utf8JsonWriter writer, (Route Target, string Id, bool Stop, string Text) command)
    {
        var (target, id, stop, text) = command;
        if (target.Turn.Length == 0)
        {
            writer.WriteString("type", "control_request");
            writer.WriteString("request_id", id);
            writer.WriteStartObject("request");
            writer.WriteString("subtype", stop ? "stop_task" : "send_task_message");
            writer.WriteString("task_id", target.Task);
            if (!stop)
            {
                writer.WriteString("message", text);
            }
        }
        else
        {
            writer.WriteString("id", id);
            writer.WriteString("method", stop ? "turn/interrupt" : "turn/steer");
            writer.WriteStartObject("params");
            writer.WriteString("threadId", target.Task);
            writer.WriteString(stop ? "turnId" : "expectedTurnId", target.Turn);
            if (!stop)
            {
                writer.WriteStartArray("input");
                writer.WriteStartObject();
                writer.WriteString("type", "text");
                writer.WriteString("text", text);
                writer.WriteEndObject();
                writer.WriteEndArray();
            }
        }

        writer.WriteEndObject();
    }

    /// <summary>Looks up an active capability.</summary>
    /// <param name="route">Opaque identifier.</param>
    /// <returns>Current provider destination.</returns>
    private Route? Find(Guid route)
    {
        foreach (var pair in _routes)
        {
            if (pair.Value.Id == route)
            {
                return pair.Value;
            }
        }

        return null;
    }

    /// <summary>Completes a pending command and absorbs late replies.</summary>
    /// <param name="id">Request identifier.</param>
    /// <param name="success">Whether the provider accepted it.</param>
    /// <returns>Whether the identifier belongs to a child request.</returns>
    private bool Reply(string id, bool success)
    {
        if (_pending.TryGetValue(id, out var reply))
        {
            _ = reply.TrySetResult(success);
        }

        return id.StartsWith(Prefix, StringComparison.Ordinal);
    }

    /// <summary>Reuses an unchanged route until the next turn.</summary>
    /// <param name="task">Provider task identifier.</param>
    /// <param name="turn">Codex turn, empty for Claude.</param>
    /// <param name="messages">Whether the child accepts messages.</param>
    /// <returns>Opaque capability.</returns>
    private Guid Register(string task, string turn, bool messages)
    {
        if (!_routes.TryGetValue(task, out var route) || route.Turn != turn || route.CanMessage != messages)
        {
            route = new(Guid.NewGuid(), task, turn, messages);
            _routes[task] = route;
        }

        return route.Id;
    }

    /// <summary>A process-local destination.</summary>
    /// <param name="Id">Opaque route.</param>
    /// <param name="Task">Provider task or thread.</param>
    /// <param name="Turn">Active Codex turn.</param>
    /// <param name="CanMessage">Whether messaging is supported.</param>
    private sealed record Route(Guid Id, string Task, string Turn, bool CanMessage);
}
