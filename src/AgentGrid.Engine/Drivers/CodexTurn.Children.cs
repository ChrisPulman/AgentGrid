// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Separates child conversations while keeping the provider's aggregate usage.</summary>
internal sealed partial class CodexTurn
{
    /// <summary>Routes for active turns.</summary>
    private readonly NativeChildControls _childControls = new(process);

    /// <summary>Display identifiers scoped to this attempt.</summary>
    private readonly Dictionary<string, string> _children = [];

    /// <summary>Older thread-spawn sessions without the v2 agent path.</summary>
    private readonly HashSet<string> _legacyChildren = [];

    /// <summary>Current turn of each child.</summary>
    private readonly Dictionary<string, string> _turns = [];

    /// <summary>Messages already shown through streaming or completion.</summary>
    private readonly HashSet<(string Thread, string Message)> _shown = [];

    /// <summary>Children whose full turn stream takes precedence over snapshots.</summary>
    private readonly HashSet<string> _observed = [];

    /// <summary>Last collaboration summary for providers that only report snapshots.</summary>
    private readonly Dictionary<string, string> _summaries = [];

    /// <summary>Converts a provider snapshot to a display state.</summary>
    /// <param name="report">Collaboration state.</param>
    /// <returns>State label.</returns>
    private static string SnapshotState(JsonCursor report) => report[JsonNames.Status].GetString() switch
    {
        "pendingInit" => "Starting",
        "running" => "Running",
        "completed" => "Completed",
        "errored" or "notFound" => "Failed",
        "shutdown" or "interrupted" => "Stopped",
        _ => string.Empty,
    };

    /// <summary>Obtains an opaque display identity.</summary>
    /// <param name="thread">Provider conversation.</param>
    /// <returns>Display identity.</returns>
    private string ChildId(string thread)
    {
        ref var id = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(_children, thread, out _);
        return id ??= Guid.NewGuid().ToString("N");
    }

    /// <summary>Associates nested helpers with their parent.</summary>
    /// <param name="thread">Conversation metadata.</param>
    private void DescribeChild(JsonCursor thread)
    {
        var id = thread[JsonNames.Id].GetString();
        var parent = thread["parentThreadId"u8].GetString();
        if (id.Length == 0 || parent.Length == 0 || id == Thread || Thread.Length == 0)
        {
            return;
        }

        var spawn = thread["source"u8]["subAgent"u8]["thread_spawn"u8];
        if (spawn.Exists && !spawn["agent_path"u8].Exists)
        {
            _ = _legacyChildren.Add(id);
        }

        sink.Activity(new NativeChildEvent(ChildId(id), string.Empty) { Name = thread["agentNickname"u8].GetString(), ParentId = parent == Thread ? string.Empty : ChildId(parent) }.ToActivity());
    }

    /// <summary>Opens a route for the observed turn.</summary>
    /// <param name="thread">Child conversation.</param>
    /// <param name="turn">Provider turn.</param>
    private void StartChild(string thread, string turn)
    {
        _ = _observed.Add(thread);
        _turns[thread] = turn;
        sink.Controls = _childControls;
        var canMessage = turn.Length > 0 && _legacyChildren.Contains(thread);
        var route = _childControls.RegisterCodex(thread, turn, canMessage);
        sink.Activity(new NativeChildEvent(ChildId(thread), "Running") { ControlId = route, CanMessage = canMessage }.ToActivity());
    }

    /// <summary>Ignores stale completions from older turns.</summary>
    /// <param name="thread">Child conversation.</param>
    /// <param name="turn">Completed turn.</param>
    /// <returns>Whether the child has ended.</returns>
    private bool FinishChild(string thread, JsonCursor turn)
    {
        var id = turn[JsonNames.Id].GetString();
        if (id.Length > 0 && _turns.TryGetValue(thread, out var active) && active.Length > 0 && active != id)
        {
            return false;
        }

        _childControls.Remove(thread);
        _ = _turns.Remove(thread);
        var state = turn[JsonNames.Status].GetString() switch
        {
            "failed" => "Failed",
            "interrupted" or "cancelled" => "Stopped",
            _ => "Completed",
        };
        sink.Activity(new NativeChildEvent(ChildId(thread), state).ToActivity());
        return true;
    }

    /// <summary>Shows answers once, excluding reasoning and tool output deltas.</summary>
    /// <param name="method">Notification name.</param>
    /// <param name="parameters">Notification body.</param>
    /// <param name="thread">Child conversation.</param>
    private void HandleChildNews(JsonCursor method, JsonCursor parameters, string thread)
    {
        var item = parameters["item"u8];
        if (parameters[TextMember].Exists)
        {
            sink.Working();
        }

        if (method.Is("item/agentMessage/delta"u8))
        {
            var key = (thread, parameters["itemId"u8].GetString());
            var first = _shown.Add(key);
            sink.Activity(new NativeChildEvent(ChildId(thread), string.Empty) { Text = (first ? "\n" : string.Empty) + parameters[TextMember].GetString() }.ToActivity());
        }
        else if (method.Is("item/completed"u8) && item["type"u8].Is("agentMessage"u8) && _shown.Add((thread, item[JsonNames.Id].GetString())))
        {
            sink.Activity(new NativeChildEvent(ChildId(thread), string.Empty) { Text = $"\n{item["text"u8].GetString()}" }.ToActivity());
        }
        else
        {
            HandleState(method, parameters);
        }
    }

    /// <summary>Handles Codex versions that supply only collaboration snapshots.</summary>
    /// <param name="item">Completed provider item.</param>
    private void DescribeCollaboration(JsonCursor item)
    {
        var parent = item["senderThreadId"u8].GetString();
        var states = item["agentsStates"u8];
        while (states.MoveNext(out var thread, out var report))
        {
            if (thread.Length == 0 || thread == Thread || _observed.Contains(thread))
            {
                continue;
            }

            var state = SnapshotState(report);
            var summary = report[JsonNames.Message].GetString();
            var text = summary.Length > 0 && _summaries.GetValueOrDefault(thread) != summary ? $"\n{summary}" : string.Empty;
            if (summary.Length > 0)
            {
                _summaries[thread] = summary;
            }

            var owner = parent.Length > 0 && parent != Thread ? ChildId(parent) : string.Empty;
            sink.Activity(new NativeChildEvent(ChildId(thread), state) { ParentId = owner, Text = text }.ToActivity());
        }
    }
}
