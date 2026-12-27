// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.App.Services;

/// <summary>Remembers the names that the user gave to tasks, and which tasks the user has deleted. A host that was away still has those.</summary>
internal static class TaskRecords
{
    /// <summary>The most entries to keep. A host remembers far fewer tasks.</summary>
    private const int Limit = 1000;

    /// <summary>Finds the name of a task.</summary>
    /// <param name="settings">What the master remembers.</param>
    /// <param name="taskId">The task.</param>
    /// <returns>The name, or <see langword="null"/> when the user gave none.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string? FindTitle(MasterSettings settings, Guid taskId) => Array.Find(settings.Titles, item => item.TaskId == taskId)?.Title;

    /// <summary>Checks whether the user has deleted a task.</summary>
    /// <param name="settings">What the master remembers.</param>
    /// <param name="taskId">The task.</param>
    /// <returns>Whether that is so.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsDeleted(MasterSettings settings, Guid taskId) => Array.IndexOf(settings.Deleted, taskId) >= 0;

    /// <summary>Remembers the name of a conversation. It belongs to its newest task.</summary>
    /// <param name="settings">What the master remembers.</param>
    /// <param name="taskIds">All tasks of the conversation, the newest last.</param>
    /// <param name="title">The name, or an empty string for none.</param>
    /// <returns>What to remember now.</returns>
    internal static MasterSettings SetTitle(MasterSettings settings, IReadOnlyList<Guid> taskIds, string title)
    {
        var known = new HashSet<Guid>(taskIds);
        var others = Array.FindAll(settings.Titles, item => !known.Contains(item.TaskId));
        return settings with { Titles = title.Length == 0 ? others : Trim<TaskTitle>([.. others, new(taskIds[^1], title)]) };
    }

    /// <summary>Remembers that tasks are deleted.</summary>
    /// <param name="settings">What the master remembers.</param>
    /// <param name="taskIds">The tasks.</param>
    /// <returns>What to remember now.</returns>
    internal static MasterSettings Delete(MasterSettings settings, IReadOnlyList<Guid> taskIds)
    {
        var deleted = new HashSet<Guid>(taskIds);
        return SetTitle(settings, taskIds, string.Empty) with
        {
            Deleted = [.. new HashSet<Guid>([.. settings.Deleted, .. taskIds])],
            Queue = Array.FindAll(settings.Queue, task => !deleted.Contains(task.TaskId)),
            Conversations = Array.FindAll(settings.Conversations, conversation => !Array.Exists(conversation.Entries, entry => entry.Summary is { } run && deleted.Contains(run.RunId))),
        };
    }

    /// <summary>Drops the oldest entries when there are too many.</summary>
    /// <typeparam name="T">The kind of entry.</typeparam>
    /// <param name="items">The entries, the newest last.</param>
    /// <returns>The entries to keep.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static T[] Trim<T>(T[] items) => items.Length > Limit ? items[^Limit..] : items;
}
