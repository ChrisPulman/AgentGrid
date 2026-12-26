// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests.Fakes;

/// <summary>Owns scheduled tasks that no host starts by itself.</summary>
internal sealed class FakeScheduleOwner : IScheduleOwner
{
    /// <summary>Gets or sets why no task can start.</summary>
    public string Problem { get; set; } = string.Empty;

    /// <summary>Gets the prompts of the tasks that have started.</summary>
    public List<string> Started { get; } = [];

    /// <summary>Gets the tasks that were saved last.</summary>
    public IReadOnlyList<ScheduledTask> Saved { get; private set; } = [];

    /// <inheritdoc/>
    public string Run(ScheduledTask task)
    {
        if (Problem.Length == 0)
        {
            Started.Add(task.Prompt);
        }

        return Problem;
    }

    /// <inheritdoc/>
    public void SaveSchedule(ScheduledTask[] tasks, bool isChanged) => Saved = tasks;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public HostViewModel? FindDuty(ScheduledTask task) => null;
}
