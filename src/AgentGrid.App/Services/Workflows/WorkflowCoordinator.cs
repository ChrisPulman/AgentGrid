// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Workflows;

/// <summary>Serializes durable workflow transitions on the Master dispatcher.</summary>
internal sealed partial class WorkflowCoordinator
{
    /// <summary>Maximum concurrent workflow children in this Master profile.</summary>
    private const int Capacity = 2;

    /// <summary>Maximum retained output characters per attempt.</summary>
    private const int OutputLimit = 16_000;

    /// <summary>Time to allow for reconnect before offering manual reconciliation.</summary>
    private const int GraceSeconds = 60;

    /// <summary>Ready checkpoint.</summary>
    private const string Ready = "Ready";

    /// <summary>Waiting checkpoint.</summary>
    private const string Waiting = "Waiting";

    /// <summary>Approval checkpoint.</summary>
    private const string Approval = "Approval";

    /// <summary>Signal checkpoint.</summary>
    private const string Signal = "Signal";

    /// <summary>Running checkpoint.</summary>
    private const string Running = "Running";

    /// <summary>Cancelling checkpoint.</summary>
    private const string Cancelling = "Cancelling";

    /// <summary>Unconfirmed checkpoint.</summary>
    private const string Unconfirmed = "Unconfirmed";

    /// <summary>Failed checkpoint.</summary>
    private const string Failed = "Failed";

    /// <summary>Blocked checkpoint.</summary>
    private const string Blocked = "Blocked";

    /// <summary>Cancelled checkpoint.</summary>
    private const string Cancelled = "Cancelled";

    /// <summary>Declined checkpoint.</summary>
    private const string Declined = "Declined";

    /// <summary>Persistent journal.</summary>
    private readonly WorkflowStore _store;

    /// <summary>Authenticated task routing.</summary>
    private readonly IWorkflowHost _host;

    /// <summary>UTC clock.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Initializes a new instance of the <see cref="WorkflowCoordinator"/> class.</summary>
    /// <param name="folder">Private Master profile.</param>
    /// <param name="host">Task router.</param>
    /// <param name="clock">Workflow clock.</param>
    /// <exception cref="IOException">The saved cursor is invalid.</exception>
    internal WorkflowCoordinator(string folder, IWorkflowHost host, TimeProvider clock)
    {
        _store = new(folder);
        _host = host;
        _clock = clock;
        Runs = _store.Load();
        foreach (var run in Runs)
        {
            WorkflowPlan.Require(run.Name, run.Steps);
            if ((uint)run.Index >= (uint)run.Steps.Length || run.Events.Length == 0)
            {
                throw new IOException("The workflow journal has an invalid step or empty timeline.");
            }
        }
    }

    /// <summary>Raised after a transition is committed.</summary>
    internal event EventHandler? Changed;

    /// <summary>Gets the latest saved runs.</summary>
    internal WorkflowRun[] Runs { get; private set; }

    /// <summary>Accepts a plan against the currently selected scope.</summary>
    /// <param name="name">Workflow label.</param>
    /// <param name="steps">Ordered tasks.</param>
    /// <exception cref="InvalidOperationException">The host rejected the scope.</exception>
    internal void Create(string name, WorkflowStep[] steps)
    {
        WorkflowPlan.Require(name, steps);
        var template = _host.Capture(steps[0].Prompt);
        var error = _host.Validate(template);
        if (error.Length > 0)
        {
            throw new InvalidOperationException(error);
        }

        var run = new WorkflowRun(Guid.NewGuid(), name.Trim(), template, [.. steps], 0, Ready, default, Guid.Empty, [], string.Empty);
        Begin(run, 0);
    }

    /// <summary>Advances each cursor once. Unknown children keep their slot until reconciled.</summary>
    internal void Tick()
    {
        foreach (var run in Runs)
        {
            switch (run.Phase)
            {
                case Waiting when _clock.GetUtcNow() >= run.Due:
                {
                    Gate(run);
                    break;
                }

                case Ready when Array.FindAll(Runs, HasChild).Length < Capacity:
                {
                    Dispatch(run);
                    break;
                }

                case Running or Cancelling or Unconfirmed:
                {
                    Observe(run);
                    break;
                }
            }
        }
    }

    /// <summary>Tests whether a run owns a slot.</summary>
    /// <param name="run">Saved cursor.</param>
    /// <returns>Whether the child could still be active.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static bool HasChild(WorkflowRun run) => run.Phase is Running or Cancelling or Unconfirmed;

    /// <summary>Reconstructs a child using only the pinned scope and its approved instructions.</summary>
    /// <param name="run">Current cursor.</param>
    /// <returns>The child task.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static TaskRequest Request(WorkflowRun run) =>
        run.Template with { TaskId = run.ChildId, Prompt = run.Steps[run.Index].Prompt };

    /// <summary>Initializes the next step or finishes the plan.</summary>
    /// <param name="run">Prior cursor.</param>
    /// <param name="index">Next position.</param>
    private void Begin(WorkflowRun run, int index)
    {
        if (index >= run.Steps.Length)
        {
            Record(run with { ChildId = Guid.Empty }, run.Outcome, "Workflow finished.");
            return;
        }

        var delay = run.Steps[index].WaitSeconds;
        var next = run with { Index = index, Attempt = 0, StopRequested = false, ChildId = Guid.Empty, Due = _clock.GetUtcNow().AddSeconds(delay) };
        if (delay > 0)
        {
            Record(next, Waiting, "Waiting for the scheduled start.");
            return;
        }

        Gate(next);
    }

    /// <summary>Waits for a named signal when requested.</summary>
    /// <param name="run">Current cursor.</param>
    private void Gate(WorkflowRun run)
    {
        var signal = run.Steps[run.Index].Signal;
        if (signal.Length > 0)
        {
            Record(run, Signal, $"Waiting for signal “{signal}”.");
            return;
        }

        Review(run);
    }

    /// <summary>Checks whether the next attempt requires human approval.</summary>
    /// <param name="run">Current cursor.</param>
    private void Review(WorkflowRun run)
    {
        if (run.Steps[run.Index].Approval)
        {
            Record(run, Approval, "Review this step before starting it.");
            return;
        }

        Record(run, Ready, "Queued for an available workflow slot.");
    }

    /// <summary>Returns a transition without persisting an intermediate cursor.</summary>
    /// <param name="run">Prior state.</param>
    /// <param name="phase">Next state.</param>
    /// <param name="detail">Timeline entry.</param>
    /// <returns>The updated run.</returns>
    private WorkflowRun Append(WorkflowRun run, string phase, string detail)
    {
        var entry = new WorkflowEvent(_clock.GetUtcNow(), run.Index, phase, run.ChildId, detail);
        return run with { Phase = phase, Detail = detail, Events = [.. run.Events, entry] };
    }

    /// <summary>Commits before exposing a transition or starting a child.</summary>
    /// <param name="run">Workflow cursor.</param>
    /// <param name="phase">Next state.</param>
    /// <param name="detail">Timeline entry.</param>
    private void Record(WorkflowRun run, string phase, string detail)
    {
        var next = Append(run, phase, detail);
        var index = Array.FindIndex(Runs, item => item.Id == run.Id);
        WorkflowRun[] updated = index < 0 ? [.. Runs, next] : [.. Runs];
        updated[index < 0 ? Runs.Length : index] = next;
        _store.Save(updated);
        Runs = updated;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
