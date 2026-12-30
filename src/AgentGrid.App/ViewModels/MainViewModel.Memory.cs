// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Client;

namespace AgentGrid.App.ViewModels;

/// <summary>Routes memory management to the selected task's orchestrator.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Bounds a Master request to an offline or slow leader.</summary>
    private const int MemoryTimeoutSeconds = 30;

    /// <summary>Allows the four-minute installer deadline plus the normal response budget.</summary>
    private const int SetupTimeoutSeconds = 270;

    /// <summary>The lazily created task memory controls.</summary>
    private TaskMemoryViewModel? _memory;

    /// <summary>Gets the task memory review controls.</summary>
    public TaskMemoryViewModel Memory => _memory ??= new(() => Selected, ReadTaskMemoryAsync);

    /// <summary>Calls the current orchestrator over its authenticated connection.</summary>
    /// <param name="thread">The selected task.</param>
    /// <param name="operation">The operation.</param>
    /// <param name="text">The reviewed text.</param>
    /// <returns>The result.</returns>
    /// <exception cref="InvalidOperationException">The selected leader is offline.</exception>
    private async Task<string> ReadTaskMemoryAsync(ThreadViewModel thread, string operation, string text)
    {
        var hostId = thread.ReportedRoute?.HostId ?? thread.HostId;
        if (FindHost(hostId) is not { IsOnline: true } host)
        {
            throw new InvalidOperationException(TaskMemoryViewModel.Offline);
        }

        var setup = operation is "status" or HostCalls.EnableLocalMemory or HostCalls.EnableCloudMemory;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(setup ? SetupTimeoutSeconds : MemoryTimeoutSeconds));
        var taskId = thread.TaskId;
        var response = await HostCalls.MemoryAsync(host.Link, taskId, operation, text, timeout.Token);
        if (operation is HostCalls.EnableLocalMemory or HostCalls.EnableCloudMemory && taskId == thread.TaskId)
        {
            thread.SharedMemory = true;
            thread.AllowCloudMemory = operation == HostCalls.EnableCloudMemory;
            SaveConversations();
        }

        return response;
    }
}
