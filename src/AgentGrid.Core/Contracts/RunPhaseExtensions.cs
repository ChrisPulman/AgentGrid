// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Provides questions about a <see cref="RunPhase"/>.</summary>
internal static class RunPhaseExtensions
{
    /// <summary>Extends a run phase.</summary>
    /// <param name="phase">The phase to inspect.</param>
    extension(RunPhase phase)
    {
        /// <summary>Gets a value indicating whether the run can no longer change.</summary>
        public bool IsFinished => phase is RunPhase.Completed or RunPhase.Failed or RunPhase.Cancelled;
    }
}
