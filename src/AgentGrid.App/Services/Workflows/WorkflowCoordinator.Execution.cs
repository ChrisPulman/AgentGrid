// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services.Workflows;

/// <summary>Dispatches and reconciles attempts without automatically replaying uncertain work.</summary>
internal sealed partial class WorkflowCoordinator
{
    /// <summary>Accepts a user decision for the current phase only.</summary>
    /// <param name="id">Workflow identifier.</param>
    /// <param name="action">Decision.</param>
    /// <param name="value">Exact signal value when applicable.</param>
    /// <exception cref="InvalidOperationException">The decision does not match the current checkpoint.</exception>
    internal void Act(Guid id, string action, string value)
    {
        var run = Array.Find(Runs, item => item.Id == id)
            ?? throw new InvalidOperationException("Select a saved workflow.");
        switch (action, run.Phase)
        {
            case ("approve", Approval):
            {
                Record(run, Ready, "Approved for this attempt.");
                break;
            }

            case ("decline", Approval):
            {
                Stop(run, Declined);
                break;
            }

            case ("signal", Signal) when AgentGrid.Core.Security.Secrets.AreEqual(value, run.Steps[run.Index].Signal):
            {
                Review(Append(run, "Received", value));
                break;
            }

            case ("retry", Failed):
            {
                Retry(run);
                break;
            }

            case ("resume", Blocked):
            {
                Review(run);
                break;
            }

            case ("cancel", Ready or Waiting or Approval or Signal or Blocked or Failed or Running or Unconfirmed):
            {
                Cancel(run);
                break;
            }

            case ("absent", Unconfirmed):
            {
                Missing(run);
                break;
            }

            default:
                throw new InvalidOperationException("Check the current workflow step and the exact signal name.");
        }
    }

    /// <summary>Starts only after persisting the attempt identifier.</summary>
    /// <param name="run">Queued step.</param>
    private void Dispatch(WorkflowRun run)
    {
        var child = run with { ChildId = Guid.NewGuid(), Due = _clock.GetUtcNow().AddSeconds(GraceSeconds) };
        var request = Request(child);
        var reason = _host.Validate(request);
        if (reason.Length > 0)
        {
            Record(run, Blocked, reason);
            return;
        }

        Record(child, Running, "Starting the child task.");
        if (!_host.StartChild(request))
        {
            Record(Runs[Array.FindIndex(Runs, item => item.Id == run.Id)], Unconfirmed, "Dispatch was not confirmed. Verify the child before retrying.");
        }
    }

    /// <summary>Recovers an attempt by identity even after a Master restart.</summary>
    /// <param name="run">Dispatched child.</param>
    private void Observe(WorkflowRun run)
    {
        var request = Request(run);
        var observed = _host.Observe(request);
        if (observed.Phase is null)
        {
            if (run.Phase != Unconfirmed && _clock.GetUtcNow() >= run.Due)
            {
                Record(run, Unconfirmed, "Reconnect the orchestrator or verify that the child did not run.");
            }

            return;
        }

        if (observed.Phase is RunPhase.Completed or RunPhase.Failed or RunPhase.Cancelled)
        {
            Finish(run, observed);
            return;
        }

        if (run.Phase == Unconfirmed)
        {
            Record(run, run.StopRequested ? Cancelling : Running, "Child reconnected.");
        }

        if (run.StopRequested)
        {
            _host.CancelChild(request);
        }
    }

    /// <summary>Records output and advances the cursor in a single journal write.</summary>
    /// <param name="run">Current attempt.</param>
    /// <param name="observed">Terminal state.</param>
    private void Finish(WorkflowRun run, WorkflowObservation observed)
    {
        var output = observed.Output;
        if (output.Length > OutputLimit)
        {
            output = string.Concat(output.AsSpan(0, OutputLimit), "… [truncated]");
        }

        var done = Append(run, $"Child {observed.Phase}", output);
        if (run.StopRequested)
        {
            Stop(done, Cancelled);
        }
        else if (observed.Phase == RunPhase.Completed)
        {
            Begin(done, run.Index + 1);
        }
        else if (observed.Phase == RunPhase.Cancelled)
        {
            Stop(done, Cancelled);
        }
        else if (run.Attempt < run.Steps[run.Index].Retries)
        {
            Retry(done);
        }
        else
        {
            Record(done, Failed, "Review the failed attempt before retrying or cancelling.");
        }
    }

    /// <summary>Rechecks approval and policy for a fresh attempt.</summary>
    /// <param name="run">Failed attempt.</param>
    private void Retry(WorkflowRun run)
    {
        var next = run with { ChildId = Guid.Empty, Attempt = run.Attempt + 1 };
        Review(Append(next, "Retry", "A new attempt was requested."));
    }

    /// <summary>Persists cancellation before contacting the orchestrator.</summary>
    /// <param name="run">Current cursor.</param>
    private void Cancel(WorkflowRun run)
    {
        if (run.Phase is Running or Unconfirmed)
        {
            Record(run with { Outcome = Cancelled, StopRequested = true, Due = _clock.GetUtcNow().AddSeconds(GraceSeconds) }, Cancelling, "Waiting for the child to stop.");
            _host.CancelChild(Request(run));
            return;
        }

        Stop(run, Cancelled);
    }

    /// <summary>Handles an operator-confirmed missing task.</summary>
    /// <param name="run">Unconfirmed attempt.</param>
    /// <exception cref="InvalidOperationException">The child is known again.</exception>
    private void Missing(WorkflowRun run)
    {
        if (_host.Observe(Request(run)).Phase is not null)
        {
            throw new InvalidOperationException("The child has reconnected. Check its status before continuing.");
        }

        if (run.StopRequested)
        {
            Stop(run, Cancelled);
            return;
        }

        Record(run, Failed, "Child confirmed absent. Retry to start a new attempt.");
    }

    /// <summary>Skips remaining regular work and never replays a completed cleanup step.</summary>
    /// <param name="run">Current cursor.</param>
    /// <param name="outcome">Reason to stop.</param>
    private void Stop(WorkflowRun run, string outcome)
    {
        var next = Array.FindIndex(run.Steps, run.Index + 1, static step => step.Cleanup);
        var stopped = Append(run with { Outcome = outcome }, outcome, "Skipping remaining regular steps.");
        Begin(stopped, next < 0 ? run.Steps.Length : next);
    }
}
