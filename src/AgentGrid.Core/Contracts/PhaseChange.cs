// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a new phase.</summary>
/// <param name="Phase">The phase.</param>
/// <param name="Failure">Why the run failed.</param>
/// <param name="Message">An explanation, or an empty string.</param>
internal readonly record struct PhaseChange(RunPhase Phase, RunFailure Failure, string Message)
{
    /// <summary>Initializes a new instance of the <see cref="PhaseChange"/> struct without an explanation.</summary>
    /// <param name="phase">The phase.</param>
    public PhaseChange(RunPhase phase)
        : this(phase, RunFailure.None, string.Empty)
    {
    }
}
