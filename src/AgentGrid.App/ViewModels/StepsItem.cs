// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Holds what an agent did between two texts: the commands, the edits and the other tools. It takes one line until the user opens it.</summary>
internal sealed class StepsItem() : TranscriptItem(ItemKind.Activity, string.Empty)
{
    /// <summary>The steps.</summary>
    private readonly List<string> _steps = [];

    /// <summary>Gets or sets a value indicating whether every step is shown.</summary>
    public bool IsExpanded
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(Details));
            }
        }
    }

    /// <summary>Gets every step in full. The text is only made when it is shown.</summary>
    public string Details => IsExpanded ? string.Join('\n', _steps) : string.Empty;

    /// <summary>Adds a step.</summary>
    /// <param name="activity">The step.</param>
    internal void Add(in RunActivity activity)
    {
        var step = activity.Detail.Length > 0 ? $"{activity.Title}: {activity.Detail}" : activity.Title;
        _steps.Add(step);
        var line = GetLine(step);
        Text = _steps.Count == 1 ? line : $"{_steps.Count} steps. Last: {line}";
        if (IsExpanded)
        {
            Raise(nameof(Details));
        }
    }

    /// <summary>Gets the first line of a step.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The line.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GetLine(string step) => step.IndexOf('\n', StringComparison.Ordinal) is > 0 and var end ? $"{step[..end].TrimEnd('\r')}…" : step;
}
