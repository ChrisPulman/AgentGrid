// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Observes native children without changing the parent turn.</summary>
internal sealed partial class ClaudeTurn
{
    /// <summary>The terminal report type.</summary>
    private const string ChildNotification = "task_notification";

    /// <summary>The active child state.</summary>
    private const string ChildRunning = "Running";

    /// <summary>Routes native child controls.</summary>
    private readonly NativeChildControls _childControls = new(process);

    /// <summary>Separates identifiers reused by later processes.</summary>
    private readonly string _childScope = $"claude:{Guid.NewGuid():N}:";

    /// <summary>Maps native identifiers to scoped children.</summary>
    private readonly Dictionary<string, string> _childIds = [];

    /// <summary>Tracks streamed message text.</summary>
    private readonly HashSet<string> _childStreams = [];

    /// <summary>Tracks reports already delivered.</summary>
    private readonly HashSet<string> _childReports = [];

    /// <summary>Tracks the current message per child.</summary>
    private readonly Dictionary<string, string> _childMessages = [];

    /// <summary>Tracks cumulative child usage.</summary>
    private readonly Dictionary<string, RunUsage> _childUsage = [];

    /// <summary>Retains capabilities across sparse progress events.</summary>
    private readonly Dictionary<string, (Guid Route, bool Messages)> _childRoutes = [];

    /// <summary>Gets the usage property.</summary>
    private static ReadOnlySpan<byte> ChildUsageName => "usage"u8;

    /// <summary>Gets the native task kind property.</summary>
    private static ReadOnlySpan<byte> ChildTaskType => "task_type"u8;

    /// <summary>Gets the native parent property.</summary>
    private static ReadOnlySpan<byte> ChildParentTool => "parent_tool_use_id"u8;

    /// <summary>Normalizes terminal states.</summary>
    /// <param name="status">Native state.</param>
    /// <returns>Normalized state.</returns>
    private static string ChildTerminalState(string status) => status switch
    {
        "completed" => "Completed",
        "failed" => "Failed",
        "stopped" => "Stopped",
        _ => string.Empty,
    };

    /// <summary>Separates native child replies from parent initialization.</summary>
    /// <param name="response">Control response.</param>
    /// <returns>Parent outcome when applicable.</returns>
    private RunOutcome? ReadControlAnswer(JsonCursor response) => _childControls.TryClaudeReply(response) ? null : ReadAnswer(response);

    /// <summary>Dispatches child observations.</summary>
    /// <param name="type">Message type.</param>
    /// <param name="root">Message.</param>
    /// <param name="line">Original JSON.</param>
    private void FollowChildren(JsonCursor type, JsonCursor root, ReadOnlySpan<byte> line)
    {
        if (type.Is("system"u8))
        {
            ReadChildSystem(root);
        }
        else if (type.Is("assistant"u8))
        {
            ReadChildMessage(root, line);
        }
        else if (type.Is("stream_event"u8))
        {
            ReadChildPiece(root);
        }
    }

    /// <summary>Reads lifecycle reports and snapshots.</summary>
    /// <param name="root">System message.</param>
    private void ReadChildSystem(JsonCursor root)
    {
        var subtype = root[JsonNames.Subtype].GetString();
        if (subtype == "background_tasks_changed")
        {
            var tasks = root["tasks"u8];
            while (tasks.MoveNext(out var task))
            {
                if (task[ChildTaskType].Is("local_agent"u8))
                {
                    ReadChildTask(task, "task_progress");
                }
            }
        }
        else if (subtype is "task_started" or "task_progress" or ChildNotification)
        {
            ReadChildTask(root, subtype);
        }
    }

    /// <summary>Reads one task report.</summary>
    /// <param name="root">Task.</param>
    /// <param name="subtype">Report type.</param>
    private void ReadChildTask(JsonCursor root, string subtype)
    {
        if (root["ambient"u8].Token == JsonTokenType.True || root[ChildTaskType].Is("local_bash"u8))
        {
            return;
        }

        var task = root["task_id"u8].GetString();
        var tool = root["tool_use_id"u8].GetString();
        var id = ChildId(tool.Length > 0 ? tool : task);
        if (id.Length == 0)
        {
            return;
        }

        if (task.Length > 0)
        {
            _childIds[task] = id;
        }

        var state = subtype == ChildNotification ? ChildTerminalState(root[JsonNames.Status].GetString()) : ChildRunning;
        var route = ChildRoute(root, task, subtype);
        var usage = root[ChildUsageName];
        var input = usage["input_tokens"u8];
        var output = usage["output_tokens"u8];
        var report = new NativeChildEvent(id, state)
        {
            Name = root["workflow_name"u8].GetString(),
            ParentId = ChildId(root[ChildParentTool].GetString()),
            Text = root["description"u8].GetString(),
            ControlId = route.Route,
            CanMessage = route.Messages,
            InputTokens = input.Exists ? input.GetInt64() : null,
            OutputTokens = output.Exists ? output.GetInt64() : null,
        };
        if (_childReports.Add($"state:{id}:{state}:{report.Text}:{report.InputTokens}:{report.OutputTokens}:{route}"))
        {
            sink.Activity(report.ToActivity());
        }
    }

    /// <summary>Retains a capability until terminal notification.</summary>
    /// <param name="root">Task report.</param>
    /// <param name="task">Task identifier.</param>
    /// <param name="subtype">Report type.</param>
    /// <returns>Active route.</returns>
    private (Guid Route, bool Messages) ChildRoute(JsonCursor root, string task, string subtype)
    {
        if (task.Length == 0)
        {
            return default;
        }

        if (subtype == ChildNotification)
        {
            _childControls.Remove(task);
            _ = _childRoutes.Remove(task);
            return default;
        }

        var route = _childRoutes.GetValueOrDefault(task);
        if (root[ChildTaskType].Is("local_agent"u8))
        {
            var advertised = root["accepts_messages"u8];
            var messages = advertised.Exists ? advertised.Token == JsonTokenType.True : route.Messages;
            route = (_childControls.RegisterClaude(task, messages), messages);
            _childRoutes[task] = route;
            sink.Controls = _childControls;
        }

        return route;
    }

    /// <summary>Reads whole public messages.</summary>
    /// <param name="root">Message envelope.</param>
    /// <param name="line">Original JSON.</param>
    private void ReadChildMessage(JsonCursor root, ReadOnlySpan<byte> line)
    {
        var message = root[JsonNames.Message];
        var child = ChildId(root[ChildParentTool].GetString());
        var messageId = message[JsonNames.Id].GetString();
        var key = $"{child}:{messageId}";
        if (messageId.Length > 0 && !_childReports.Add(key))
        {
            return;
        }

        var content = message[JsonNames.Content];
        while (content.MoveNext(out var block))
        {
            ReadChildBlock(block, child, key, line);
        }

        if (child.Length > 0 && message[ChildUsageName].Exists)
        {
            ReadChildUsage(child, message[ChildUsageName]);
        }
    }

    /// <summary>Reads public text and tool blocks.</summary>
    /// <param name="block">Content block.</param>
    /// <param name="child">Owning child.</param>
    /// <param name="key">Message key.</param>
    /// <param name="line">Original JSON.</param>
    private void ReadChildBlock(JsonCursor block, string child, string key, ReadOnlySpan<byte> line)
    {
        var name = block["name"u8].GetString();
        if (block[JsonNames.Type].Is("tool_use"u8) && name is "Agent" or "Task")
        {
            ReportChildSpawn(block, child);
        }
        else if (child.Length > 0 && block[JsonNames.Type].Is("tool_use"u8))
        {
            sink.Activity(new NativeChildEvent(child, string.Empty) { Tool = name, Text = ToolDetail.Describe(block[JsonNames.Input], line) }.ToActivity());
        }
        else if (child.Length > 0 && block[JsonNames.Type].Is("text"u8))
        {
            ReportChildText(block, child, key);
        }
    }

    /// <summary>Reports a tool-created child.</summary>
    /// <param name="block">Tool block.</param>
    /// <param name="parent">Native parent.</param>
    private void ReportChildSpawn(JsonCursor block, string parent)
    {
        var id = ChildId(block[JsonNames.Id].GetString());
        if (id.Length > 0)
        {
            sink.Activity(new NativeChildEvent(id, ChildRunning) { Name = block[JsonNames.Input]["description"u8].GetString(), ParentId = parent }.ToActivity());
        }
    }

    /// <summary>Suppresses whole-message stream echoes.</summary>
    /// <param name="block">Text block.</param>
    /// <param name="child">Owning child.</param>
    /// <param name="key">Message key.</param>
    private void ReportChildText(JsonCursor block, string child, string key)
    {
        if (!_childStreams.Contains(key) && !_childStreams.Remove($"{child}:"))
        {
            sink.Activity(new NativeChildEvent(child, string.Empty) { Text = block["text"u8].GetString() }.ToActivity());
        }
    }

    /// <summary>Adds usage to child display totals only.</summary>
    /// <param name="child">Owning child.</param>
    /// <param name="usage">Native usage.</param>
    private void ReadChildUsage(string child, JsonCursor usage)
    {
        var previous = _childUsage.GetValueOrDefault(child);
        var total = new RunUsage(
            previous.InputTokens + usage["input_tokens"u8].GetInt64() + usage["cache_read_input_tokens"u8].GetInt64() + usage["cache_creation_input_tokens"u8].GetInt64(),
            previous.OutputTokens + usage["output_tokens"u8].GetInt64());
        _childUsage[child] = total;
        sink.Activity(new NativeChildEvent(child, string.Empty) { InputTokens = total.InputTokens, OutputTokens = total.OutputTokens }.ToActivity());
    }

    /// <summary>Reads public streamed child text.</summary>
    /// <param name="root">Stream envelope.</param>
    private void ReadChildPiece(JsonCursor root)
    {
        var id = ChildId(root[ChildParentTool].GetString());
        if (id.Length == 0)
        {
            return;
        }

        var change = root["event"u8];
        if (change[JsonNames.Type].Is("message_start"u8))
        {
            _childMessages[id] = change[JsonNames.Message][JsonNames.Id].GetString();
        }

        var delta = change["delta"u8];
        if (!delta[JsonNames.Type].Is("text_delta"u8))
        {
            return;
        }

        _ = _childStreams.Add($"{id}:{_childMessages.GetValueOrDefault(id, string.Empty)}");
        sink.Activity(new NativeChildEvent(id, ChildRunning) { Text = delta["text"u8].GetString() }.ToActivity());
    }

    /// <summary>Resolves process-scoped identifiers.</summary>
    /// <param name="native">Native identifier.</param>
    /// <returns>Scoped identifier.</returns>
    private string ChildId(string native)
    {
        if (native.Length == 0)
        {
            return string.Empty;
        }

        ref var id = ref CollectionsMarshal.GetValueRefOrAddDefault(_childIds, native, out _);
        id ??= _childScope + native;
        return id;
    }
}
