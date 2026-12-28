// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Workflows;
using Avalonia.Threading;

namespace AgentGrid.App.ViewModels;

/// <summary>Resumes checkpointed workflows independently of the editor window.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Drives the dispatcher-owned workflow journal.</summary>
    private readonly DispatcherTimer _workflowTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    /// <summary>Gets the workflow state when storage is available.</summary>
    internal WorkflowCoordinator? Workflows { get; private set; }

    /// <summary>Starts the clock for a saved profile or the first editor window.</summary>
    internal void StartWorkflows()
    {
        if (_workflowTimer.IsEnabled)
        {
            return;
        }

        try
        {
            Workflows = new(_store.Folder, this, TimeProvider.System);
            _workflowTimer.Tick += AdvanceWorkflows;
            _workflowTimer.Start();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Error = $"Could not load workflows. {error.Message}";
        }
    }

    /// <summary>Restores conversations before resuming workflow observations.</summary>
    private void RestoreWorkspace()
    {
        RestoreConversations();
        _ = RestoreMachinesAsync();
        if (File.Exists(Path.Combine(_store.Folder, "workflows.json")))
        {
            StartWorkflows();
        }

        if (File.Exists(Path.Combine(_store.Folder, AgentGrid.App.Services.Automation.AutomationStore.FileName)))
        {
            StartAutomation();
        }

        Inbox.Refresh();
    }

    /// <summary>Stops execution before closing the node connections.</summary>
    private void StopWorkflows()
    {
        _workflowTimer.Stop();
        _workflowTimer.Tick -= AdvanceWorkflows;
        Workflows = null;
    }

    /// <summary>Persists pending transitions or stops on a conflicting or damaged journal.</summary>
    /// <param name="sender">Timer.</param>
    /// <param name="args">Tick notification.</param>
    private void AdvanceWorkflows(object? sender, EventArgs args)
    {
        try
        {
            Workflows?.Tick();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            StopWorkflows();
            Error = $"Workflows paused. Reopen Workflows to reload the journal. {error.Message}";
        }
    }
}
