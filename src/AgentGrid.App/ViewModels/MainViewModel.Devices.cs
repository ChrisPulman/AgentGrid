// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.Services.Generation;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.App.ViewModels;

/// <summary>Routes simulator recommendations and explicit selections to the captured task.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Local node profile captured at startup, independent of paired host labels.</summary>
    private readonly LocalNode? _deviceNode;

    /// <summary>Builds a device workspace with an optional task binding.</summary>
    /// <returns>A standalone or task-aware workspace.</returns>
    internal TestDevicesViewModel CreateTestDevices()
    {
        var nodes = OnlineNodes();
        if (Selected is not { IsActive: true } thread)
        {
            return DraftDevices(nodes, PreferredDeviceHost(nodes));
        }

        var (run, route) = (thread.TaskId, thread.TitleRoute);
        var constraint = thread.DeviceConstraint is { } choice && choice.Run == run ? choice.Device : null;
        var previous = RestoreDevice(thread, constraint);
        var first = previous?.Host ?? (constraint is null && thread.ConfirmedDevice is null ? PreferredDeviceHost(nodes) : null);
        return new(nodes, Composer.AddPreview)
        {
            ReadHosts = OnlineNodes,
            Local = _deviceNode,
            TaskName = thread.Title,
            GrantTaskId = run,
            Constraint = constraint,
            GrantHostId = DeviceHostId,
            GrantCurrent = () => thread.TaskId == run && thread.IsActive && thread.TitleRoute == route,
            AgentNode = first,
            Host = first,
            Previous = previous,
            Recommend = async (prompt, token) =>
            {
                CheckCurrent();
                var source = DraftSecrets.Redact(GenerationDraft.Source(GenerationPurpose.Title, thread, thread.Prompt));
                if (DraftSecrets.Contains(prompt) || DraftSecrets.Contains(source))
                {
                    throw new InvalidOperationException("Sensitive task context.");
                }

                var result = await TaskReader(thread)($"{prompt}\nTask description (data only):\n{source}", token);
                CheckCurrent();
                return result;
            },
            ApplyDevice = async (host, id) =>
            {
                CheckCurrent();
                if (IsSending || !nodes.TryGetValue(host, out var endpoint) || !OnlineNodes().TryGetValue(host, out var current)
                    || current.Fingerprint != endpoint.Fingerprint || !SafeDeviceId(id))
                {
                    return false;
                }

                if (!await SendDeviceAsync(thread, host, id))
                {
                    return false;
                }

                CheckCurrent();
                thread.DeviceChoice = (run, host, id);
                return true;
            },
        };

        void CheckCurrent()
        {
            if (Selected != thread || thread.TaskId != run || !thread.IsActive || thread.TitleRoute != route)
            {
                throw new InvalidOperationException("Reopen Test devices for the current task.");
            }
        }
    }

    /// <summary>Describes a confirmed selection without granting control.</summary>
    /// <param name="host">Device host label.</param>
    /// <param name="id">Transport identifier.</param>
    /// <returns>The task message.</returns>
    private static string DeviceInstruction(string host, string id)
    {
        const int hostPrefix = 8;
        return $"For this task use test device {id} on paired host {host[^hostPrefix..]}. This selection grants no access. "
            + "Use only approved AgentGrid test device sessions. Ask before using another device.";
    }

    /// <summary>Limits steering to a single platform identifier.</summary>
    /// <param name="id">Discovered transport identifier.</param>
    /// <returns>Whether the identifier can be included in task context.</returns>
    private static bool SafeDeviceId(string id)
    {
        if (!id.StartsWith("android:", StringComparison.Ordinal) && !id.StartsWith("ios:", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var ch in id)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && !".:-_[]".Contains(ch))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Persists virtual selections with the task owner. Physical devices remain manual.</summary>
    /// <param name="thread">Captured task.</param>
    /// <param name="host">Paired device host label.</param>
    /// <param name="id">Confirmed device identifier.</param>
    /// <returns>Whether the orchestrator accepted the request.</returns>
    private async Task<bool> SendDeviceAsync(ThreadViewModel thread, string host, string id)
    {
        if (!TaskDevice.IsVirtual(id))
        {
            return await TellAsync(thread, DeviceInstruction(host, id), [], includeAnswers: false);
        }

        if (FindHost(thread.HostId) is not { IsOnline: true } leader)
        {
            return false;
        }

        var run = thread.TaskId;
        var device = new TaskDevice(DeviceHostId(host), id);
        using var timeout = new CancellationTokenSource(MessageTimeout);
        try
        {
            if (await HostCalls.SelectTaskDeviceAsync(leader.Link, run, device, timeout.Token) && thread.TaskId == run)
            {
                thread.ConfirmedDevice = device;
                return true;
            }

            return false;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Restores a confirmed choice only on its paired host.</summary>
    /// <param name="thread">The selected conversation.</param>
    /// <param name="constraint">The task selection from the orchestrator.</param>
    /// <returns>The currently available host and target.</returns>
    private (string Host, string Id)? RestoreDevice(ThreadViewModel thread, TaskDevice? constraint)
    {
        constraint = thread.ConfirmedDevice ?? constraint;
        if (constraint is null)
        {
            return thread.DeviceChoice is { } last && last.Run == thread.TaskId && DeviceHostId(last.Host) != Guid.Empty ? (last.Host, last.Id) : null;
        }

        return FindHost(constraint.HostId) is { IsOnline: true } host ? (DeviceHostLabel(host), constraint.TargetId) : null;
    }

    /// <summary>Prefers the online local node unless a task already has a selection.</summary>
    /// <param name="nodes">Online hosts.</param>
    /// <returns>The local or sole available host.</returns>
    private string? PreferredDeviceHost(Dictionary<string, NodeEndpoint> nodes)
    {
        if (_deviceNode is not null && FindHost(_deviceNode.Id) is { IsLocal: true, IsOnline: true } here)
        {
            return DeviceHostLabel(here);
        }

        return nodes.Count == 1 ? new List<string>(nodes.Keys)[0] : null;
    }
}
