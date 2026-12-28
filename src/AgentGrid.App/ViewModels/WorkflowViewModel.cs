// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.IO;
using AgentGrid.App.Services.Workflows;

namespace AgentGrid.App.ViewModels;

/// <summary>Edits workflow definitions and operates durable runs.</summary>
internal sealed class WorkflowViewModel : ViewModel
{
    /// <summary>Durable execution owner.</summary>
    private readonly WorkflowCoordinator _coordinator;

    /// <summary>Child task navigator.</summary>
    private readonly IWorkflowHost _host;

    /// <summary>Initializes a new instance of the <see cref="WorkflowViewModel"/> class.</summary>
    /// <param name="coordinator">Execution owner.</param>
    /// <param name="host">Child task navigator.</param>
    internal WorkflowViewModel(WorkflowCoordinator coordinator, IWorkflowHost host)
    {
        _coordinator = coordinator;
        _host = host;
        AddStep();
        Refresh();
    }

    /// <summary>Gets or sets the new workflow name.</summary>
    public string Name { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the editable definition.</summary>
    public ObservableCollection<WorkflowStepRow> Steps { get; } = [];

    /// <summary>Gets or sets the inspected draft step.</summary>
    public WorkflowStepRow? SelectedStep { get; set => Set(ref field, value); }

    /// <summary>Gets the durable run snapshots.</summary>
    public WorkflowRun[] Runs { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets or sets the inspected run.</summary>
    public WorkflowRun? SelectedRun
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            ConfirmAbsent = false;
            Events = value is null ? [] : Array.ConvertAll(value.Events, item => new WorkflowEventRow(item, value.Steps[item.Index].Name));
            SelectedEvent = Events.Length == 0 ? null : Events[^1];
            Raise(nameof(HasRun));
            Raise(nameof(Status));
            Raise(nameof(Instructions));
            Raise(nameof(Scope));
            Raise(nameof(CanConfirmAbsent));
            Raise(nameof(CanApprove));
            Raise(nameof(CanSignal));
            Raise(nameof(CanRetry));
            Raise(nameof(CanResume));
            Raise(nameof(CanCancel));
            Raise(nameof(ExpectedSignal));
            Raise(nameof(CanOpenChild));
        }
    }

    /// <summary>Gets or sets the selected event.</summary>
    public WorkflowEventRow? SelectedEvent
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(EventDetail));
            Raise(nameof(CanOpenChild));
        }
    }

    /// <summary>Gets the selected event detail or child output.</summary>
    public string EventDetail => SelectedEvent?.Item.Detail ?? "Select an event to inspect its detail and child output.";

    /// <summary>Gets the event timeline.</summary>
    public WorkflowEventRow[] Events { get; private set => Set(ref field, value); } = [];

    /// <summary>Gets whether a run is selected.</summary>
    public bool HasRun => SelectedRun is not null;

    /// <summary>Gets the current execution description.</summary>
    public string Instructions => SelectedRun is { } run ? run.Steps[run.Index].Prompt : string.Empty;

    /// <summary>Gets the pinned execution scope.</summary>
    public string Scope => SelectedRun?.Template is { Orchestrators: [var leader] } request
        ? $"{leader.Name} · {leader.Permission} · {request.Project?.Name ?? "No project"}"
        : string.Empty;

    /// <summary>Gets the selected checkpoint.</summary>
    public string Status => SelectedRun is { } run
        ? $"{run.Steps[run.Index].Name}   ·   {run.Phase}   ·   Step {run.Index + 1} of {run.Steps.Length}\n{run.Detail}"
            + (run.Phase == "Waiting" ? $"\nDue {run.Due.ToLocalTime():g}" : string.Empty)
        : "Choose Create workflow to add your first steps.";

    /// <summary>Gets whether an unresolved child needs explicit verification.</summary>
    public bool CanConfirmAbsent => SelectedRun?.Phase == "Unconfirmed";

    /// <summary>Gets or sets whether child absence has been independently verified.</summary>
    public bool ConfirmAbsent { get; set => Set(ref field, value); }

    /// <summary>Gets whether a decision is pending.</summary>
    public bool CanApprove => SelectedRun?.Phase == "Approval";

    /// <summary>Gets whether a signal is pending.</summary>
    public bool CanSignal => SelectedRun?.Phase == "Signal";

    /// <summary>Gets whether a failed step can be retried.</summary>
    public bool CanRetry => SelectedRun?.Phase == "Failed";

    /// <summary>Gets whether a blocked run can be resumed.</summary>
    public bool CanResume => SelectedRun?.Phase == "Blocked";

    /// <summary>Gets whether cancellation is available.</summary>
    public bool CanCancel => SelectedRun?.Phase is "Ready" or "Waiting" or "Signal" or "Approval" or "Running" or "Failed" or "Blocked" or "Unconfirmed";

    /// <summary>Gets the expected signal text.</summary>
    public string ExpectedSignal => SelectedRun is { } run && run.Index >= 0 && run.Index < run.Steps.Length ? run.Steps[run.Index].Signal : string.Empty;

    /// <summary>Gets or sets the literal signal to deliver.</summary>
    public string Signal { get; set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether a child task can be opened.</summary>
    public bool CanOpenChild => (SelectedEvent?.Item.ChildId ?? SelectedRun?.ChildId ?? Guid.Empty) != Guid.Empty;

    /// <summary>Gets validation and operation feedback.</summary>
    public string Message { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Refreshes snapshots while preserving selection.</summary>
    internal void Refresh()
    {
        var id = SelectedRun?.Id;
        var previous = SelectedEvent?.Item;
        var follow = FollowLatest();
        var confirmed = ConfirmAbsent;
        Runs = _coordinator.Runs;
        SelectedRun = FindRun(id);
        if (!follow && previous is not null)
        {
            SelectedEvent = Array.Find(Events, row => row.Item == previous) ?? SelectedEvent;
        }

        ConfirmAbsent = confirmed && SelectedRun?.Id == id && CanConfirmAbsent;
    }

    /// <summary>Adds a draft step.</summary>
    internal void AddStep()
    {
        const int maxSteps = 32;
        if (Steps.Count >= maxSteps)
        {
            Message = "A workflow supports up to 32 steps. Remove a step before adding another.";
            return;
        }

        var step = new WorkflowStepRow { Name = $"Step {Steps.Count + 1}" };
        Steps.Add(step);
        SelectedStep = step;
    }

    /// <summary>Removes the selected draft step.</summary>
    internal void RemoveStep()
    {
        if (SelectedStep is not { } step)
        {
            return;
        }

        _ = Steps.Remove(step);
        SelectedStep = Steps.Count == 0 ? null : Steps[^1];
    }

    /// <summary>Moves the selected draft step.</summary>
    /// <param name="offset">Direction to move.</param>
    internal void MoveStep(int offset)
    {
        if (SelectedStep is not { } step)
        {
            return;
        }

        var index = Steps.IndexOf(step);
        if (index + offset < 0 || index + offset >= Steps.Count)
        {
            return;
        }

        Steps.Move(index, index + offset);
    }

    /// <summary>Validates and starts a durable definition.</summary>
    internal void Create()
    {
        try
        {
            var definition = new List<WorkflowStep>();
            foreach (var step in Steps)
            {
                definition.Add(new(step.Name, step.Prompt, step.WaitSeconds, step.Signal, step.Approval, step.Retries, step.Cleanup));
            }

            _coordinator.Create(Name.Trim(), [.. definition]);
            Message = "Workflow started. Its definition and history are saved on this Master.";
            Refresh();
            SelectedRun = Runs.Length == 0 ? null : Runs[^1];
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Message = $"Workflow could not start: {error.Message} Correct the definition or check Master storage access, then try again.";
        }
    }

    /// <summary>Performs an explicit action on the selected durable run.</summary>
    /// <param name="action">Coordinator action.</param>
    internal void Act(string action)
    {
        if (SelectedRun is not { } run)
        {
            return;
        }

        try
        {
            _coordinator.Act(run.Id, action, Signal);
            Message = string.Empty;
            Signal = string.Empty;
            Refresh();
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Message = $"Action could not complete: {error.Message} Review the current phase and try again.";
        }
    }

    /// <summary>Opens the selected timeline child's conversation.</summary>
    internal void OpenChild()
    {
        var id = SelectedEvent?.Item.ChildId ?? SelectedRun?.ChildId ?? Guid.Empty;
        if (id == Guid.Empty)
        {
            return;
        }

        try
        {
            _host.OpenChild(id);
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Message = $"The child conversation could not open: {error.Message} Check the target node connection, then try again.";
        }
    }

    /// <summary>Restores the inspected workflow or selects the first available one.</summary>
    /// <param name="id">Previous selection.</param>
    /// <returns>The matching snapshot.</returns>
    private WorkflowRun? FindRun(Guid? id) => Array.Find(Runs, run => run.Id == id) ?? (Runs.Length == 0 ? null : Runs[0]);

    /// <summary>Checks whether a new transition should scroll the timeline.</summary>
    /// <returns>Whether the latest entry was selected.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private bool FollowLatest() => Events.Length == 0 || ReferenceEquals(SelectedEvent, Events[^1]);
}
