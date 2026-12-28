// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services.Workflows;

/// <summary>Checks execution limits before accepting a plan.</summary>
internal static class WorkflowPlan
{
    /// <summary>Maximum number of named steps.</summary>
    private const int MaxSteps = 32;

    /// <summary>Maximum label length.</summary>
    private const int MaxName = 100;

    /// <summary>Maximum wait in seconds.</summary>
    private const int Week = 604_800;

    /// <summary>Maximum signal length.</summary>
    private const int MaxSignal = 80;

    /// <summary>Maximum instructions per step.</summary>
    private const int MaxPrompt = 8000;

    /// <summary>Maximum automatic retries per step.</summary>
    private const int MaxRetries = 5;

    /// <summary>Checks the plan and its cleanup suffix.</summary>
    /// <param name="name">Run label.</param>
    /// <param name="steps">Ordered steps.</param>
    /// <exception cref="InvalidOperationException">The plan cannot safely run.</exception>
    internal static void Require(string name, WorkflowStep[] steps)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxName || steps.Length is 0 or > MaxSteps)
        {
            throw new InvalidOperationException("Use a workflow name of up to 100 characters and 1 to 32 steps.");
        }

        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cleanup = false;
        foreach (var step in steps)
        {
            RequireStep(step);
            if (!labels.Add(step.Name.Trim()))
            {
                throw new InvalidOperationException("Give every step a different name.");
            }

            if (cleanup && !step.Cleanup)
            {
                throw new InvalidOperationException("Move cleanup steps to the end.");
            }

            cleanup = step.Cleanup;
        }

        if (steps[0].Cleanup)
        {
            throw new InvalidOperationException("Start with a regular step before cleanup.");
        }
    }

    /// <summary>Validates one task.</summary>
    /// <param name="step">Proposed task.</param>
    /// <exception cref="InvalidOperationException">A field is invalid.</exception>
    private static void RequireStep(WorkflowStep step)
    {
        if (string.IsNullOrWhiteSpace(step.Name) || step.Name.Length > MaxName
            || string.IsNullOrWhiteSpace(step.Prompt) || step.Prompt.Length > MaxPrompt)
        {
            throw new InvalidOperationException("Each step needs a name up to 100 characters and instructions up to 8,000 characters.");
        }

        if (step.WaitSeconds is < 0 or > Week || step.Retries is < 0 or > MaxRetries
            || InvalidSignal(step.Signal))
        {
            throw new InvalidOperationException("Use a delay of up to one week, 0 to 5 retries and a trimmed signal up to 80 characters.");
        }
    }

    /// <summary>Checks signal length and surrounding spaces.</summary>
    /// <param name="value">Exact label.</param>
    /// <returns>Whether a correction is needed.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static bool InvalidSignal(string value) => value.Length > MaxSignal || value.AsSpan().Trim().Length != value.Length;
}
