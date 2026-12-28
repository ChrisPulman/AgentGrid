// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Node;

/// <summary>A conversation identity and its host state.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="Phase">The current phase.</param>
/// <param name="Prompt">The bounded original prompt.</param>
/// <param name="IsTask">Whether this is an orchestration.</param>
/// <param name="PreviousId">The preceding turn.</param>
/// <param name="ProjectId">The associated project.</param>
/// <param name="Leader">The current lead node.</param>
internal sealed record TaskThreadItem(Guid TaskId, string Phase, string Prompt, bool IsTask, Guid PreviousId, Guid ProjectId, string Leader)
{
    /// <summary>The summary text limit.</summary>
    internal const int TextLimit = 2048;

    /// <summary>Gets the submitted queue order that started this turn.</summary>
    public Guid OrderId { get; init; }

    /// <summary>Converts an authenticated host summary.</summary>
    /// <param name="run">The retained run.</param>
    /// <returns>The bounded entry.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static TaskThreadItem From(RunSummary run) =>
        new(run.RunId, run.Phase.ToString(), Clip(run.Prompt), run.IsTask, run.PreviousId, run.Project?.Id ?? Guid.Empty, Clip(run.Leader)) { OrderId = run.OrderId };

    /// <summary>Bounds a public field.</summary>
    /// <param name="value">The field.</param>
    /// <returns>The bounded value.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Clip(string value) => value.Length > TextLimit ? value[..TextLimit] : value;
}
