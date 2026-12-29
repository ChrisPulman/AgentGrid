// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Tracks the assignment a user is discussing with the orchestrator.</summary>
internal sealed partial class ThreadViewModel
{
    /// <summary>Gets a value indicating whether a prompt refers to a specific assignment.</summary>
    public bool HasWorkerContext => WorkerContext is not null;

    /// <summary>Gets a value indicating whether a prompt may start a new turn.</summary>
    public bool ShowStart => !IsActive && !HasWorkerContext;

    /// <summary>Gets a value indicating whether this assignment still accepts steering.</summary>
    public bool CanSteerWorker => WorkerContext is { } worker && IsCurrentWorker(worker);

    /// <summary>Gets the visible destination for worker-specific messages.</summary>
    public string ContextLabel => WorkerContext is { } worker
        ? $"{(CanSteerWorker ? "Steer" : "Ended")} · {worker.Badge} · {worker.Title} · {worker.Computer}"
        : string.Empty;

    /// <summary>Gets guidance for the current prompt destination.</summary>
    public string PromptHint => WorkerContext is null ? ProjectHint : WorkerHint;

    /// <summary>Gets the selected assignment, retained on completion to avoid redirecting a draft.</summary>
    internal LaneViewModel? WorkerContext { get; private set; }

    /// <summary>Gets the steering guidance or the reason this assignment cannot be steered.</summary>
    private string WorkerHint => CanSteerWorker
        ? "Tell the orchestrator about this assignment. Enter steers immediately."
        : "This assignment ended. Select the orchestrator or another active worker.";

    /// <summary>Gets the standard guidance outside a worker conversation.</summary>
    private string ProjectHint => IsActive
        ? "Change the running task with Steer, or add the next one with Queue."
        : "Describe the task. Paste or drop images and files here.";

    /// <summary>Returns the prompt to its project context.</summary>
    internal void SelectOrchestrator() => SelectedLane = Main;

    /// <summary>Checks membership and liveness independently of display names.</summary>
    /// <param name="worker">Selected activity card.</param>
    /// <returns>Whether this worker belongs to the active run.</returns>
    internal bool IsCurrentWorker(LaneViewModel worker) =>
        IsActive && worker.Key.RunId == TaskId && worker.Key.Lane > 0 && !worker.Phase.IsFinished && _lanes.GetValueOrDefault(worker.Key) == worker;

    /// <summary>Annotates a user message for the leader without changing the draft.</summary>
    /// <param name="text">Reviewed message.</param>
    /// <returns>The steering message for the current task.</returns>
    internal string Contextualize(string text)
    {
        if (WorkerContext is not { } worker)
        {
            return text;
        }

        var label = $"{worker.Assignment} · {worker.Title}".ReplaceLineEndings(" ");
        return $"[AgentGrid worker context · {label}]\n{text}";
    }

    /// <summary>Updates composer controls after a card selection or a phase transition.</summary>
    private void RefreshContext()
    {
        Raise(nameof(HasWorkerContext));
        Raise(nameof(ShowStart));
        Raise(nameof(CanSteerWorker));
        Raise(nameof(ContextLabel));
        Raise(nameof(PromptHint));
    }
}
