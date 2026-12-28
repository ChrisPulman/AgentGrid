// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Adds up the turns of an orchestrator, so that the user sees what the whole task has taken.</summary>
/// <param name="Seconds">How long the agent has worked.</param>
/// <param name="Usage">The tokens it has used.</param>
internal readonly record struct RunTotals(int Seconds, RunUsage Usage)
{
    /// <summary>Adds the time of a turn.</summary>
    /// <param name="progress">The progress of the turn.</param>
    /// <returns>The progress of the task.</returns>
    internal RunProgress Add(RunProgress progress) => progress with { ElapsedSeconds = Seconds + progress.ElapsedSeconds };

    /// <summary>Adds the tokens of a turn.</summary>
    /// <param name="usage">The tokens of the turn.</param>
    /// <returns>The tokens of the task.</returns>
    internal RunUsage Add(in RunUsage usage) => new(
        Usage.InputTokens + usage.InputTokens,
        Usage.OutputTokens + usage.OutputTokens,
        Usage == default ? usage.CachedInputTokens : Usage.CachedInputTokens + usage.CachedInputTokens);
}
