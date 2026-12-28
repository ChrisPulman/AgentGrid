// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using AgentGrid.App.Services.Automation;
using AgentGrid.App.Services.Workflows;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns durable automation routes for this Master profile.</summary>
internal sealed partial class MainViewModel : IAutomationHost
{
    /// <summary>Drives automation even when its editor is closed.</summary>
    private readonly DispatcherTimer _automationTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Receives signed GitHub events only on loopback.</summary>
    private AutomationListener? _listener;

    /// <summary>Gets the event router.</summary>
    internal AutomationCoordinator? Automation { get; private set; }

    /// <inheritdoc/>
    async Task<string> IAutomationHost.CheckCleanAsync(TaskRequest request)
    {
        const int seconds = 15;
        var id = request.Orchestrators[0].HostId;
        var folder = request.Project?.FindFolder(id);
        if (string.IsNullOrEmpty(folder) || FindHost(id) is not { IsOnline: true } host)
        {
            return "The original project folder is unavailable.";
        }

        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            var reply = await HostCalls.RunProjectAsync(host.Link, new(ProjectAction.Read, folder), deadline.Token);
            return reply is { Problem.Length: 0, State: { Files.Length: 0, Merging.Length: 0 } }
                ? string.Empty
                : "The project must be a readable, clean Git checkout without a merge in progress.";
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return $"Git precheck unavailable. {error.Message}";
        }
    }

    /// <inheritdoc/>
    bool IAutomationHost.Submit(TaskRequest request, Guid previous)
    {
        if (previous == Guid.Empty)
        {
            return ((IWorkflowHost)this).StartChild(request);
        }

        var leader = request.Orchestrators[0];
        if (!_threads.TryGetValue(previous, out var thread) || thread.IsActive || thread.TaskId != previous
            || !SameScope(leader, thread, request.Project))
        {
            return false;
        }

        var continuation = request with
        {
            SessionId = thread.Session,
            History = thread.Session.Length == 0 ? thread.CreateHistory() : string.Empty,
            PreviousId = previous,
        };
        return SendAutomation(continuation, thread);
    }

    /// <summary>Loads routes once, including when reopening a profile.</summary>
    internal void StartAutomation()
    {
        if (Automation is not null)
        {
            return;
        }

        try
        {
            Automation = new(_store.Folder, this, this, TimeProvider.System);
            Automation.Changed += ListenForHooks;
            ListenForHooks(this, EventArgs.Empty);
            _automationTimer.Tick += TickAutomation;
            _automationTimer.Start();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Error = $"Could not open automation. {error.Message}";
        }
    }

    /// <summary>Limits session reuse to the approved project and leader.</summary>
    /// <param name="leader">Pinned leader.</param>
    /// <param name="thread">Prior task.</param>
    /// <param name="project">Pinned project.</param>
    /// <returns>Whether the conversation still matches.</returns>
    private bool SameScope(NodeProfile leader, ThreadViewModel thread, ProjectInfo? project) =>
        thread.HostId == leader.HostId && _line.HasLed(leader, thread) && thread.Project?.Id == project?.Id;

    /// <summary>Submits an approved continuation through the existing connection.</summary>
    /// <param name="request">Continuation.</param>
    /// <param name="thread">Same route's last successful child.</param>
    /// <returns>Whether the node took the task.</returns>
    private bool SendAutomation(TaskRequest request, ThreadViewModel thread)
    {
        if (FindHost(thread.HostId) is not { IsOnline: true } host || !host.Link.StartTask(request))
        {
            return false;
        }

        var leader = request.Orchestrators[0];
        var summary = new RunSummary(request.TaskId, true, Guid.Empty, 0, RunPhase.Queued, request.Prompt) { Project = request.Project, Leader = $"{leader.Name} on {host.Name}" };
        Follow(summary, host.Saved.Id, thread).Leader = leader;
        SaveConversations();
        return true;
    }

    /// <summary>Reserves the local endpoint when a webhook is explicitly enabled.</summary>
    /// <param name="sender">Router.</param>
    /// <param name="args">State change.</param>
    private void ListenForHooks(object? sender, EventArgs args)
    {
        if (Automation is not { Stopped: false } router || _listener is not null || !Array.Exists(router.Routes, static route => route.Enabled && route.Rule.Trigger != "cron"))
        {
            return;
        }

        try
        {
            _listener = new(AutomationCoordinator.Port, async request => await Dispatcher.UIThread.InvokeAsync(() => router.Receive(request)));
            router.ListenerStatus = "Listening on the local webhook endpoint.";
        }
        catch (Exception error) when (error is HttpListenerException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            router.ListenerStatus = $"Webhook listener unavailable. {error.Message}";
        }
    }

    /// <summary>Runs one guarded scheduler tick.</summary>
    /// <param name="sender">Timer.</param>
    /// <param name="args">Tick.</param>
    private async void TickAutomation(object? sender, EventArgs args)
    {
        if (Automation is not { } router)
        {
            return;
        }

        try
        {
            await router.TickAsync();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            router.Stopped = true;
            _automationTimer.Stop();
            Error = $"Automation paused. Restart the Master to reload its journal. {error.Message}";
        }
    }

    /// <summary>Stops callbacks before disconnecting nodes.</summary>
    /// <returns>Listener shutdown.</returns>
    private async ValueTask StopAutomationAsync()
    {
        _automationTimer.Stop();
        _automationTimer.Tick -= TickAutomation;
        if (Automation is { } router)
        {
            router.Stopped = true;
            router.Changed -= ListenForHooks;
        }

        if (_listener is not null)
        {
            await _listener.DisposeAsync();
        }
    }
}
