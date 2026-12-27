// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Projects;

/// <summary>Indexes local checkpoint folders until explicit deletion, independently of recent task retention.</summary>
internal static class CheckpointDeletion
{
    /// <summary>Registers a folder before its first checkpoint can be written.</summary>
    /// <param name="nodeFolder">The private node storage.</param>
    /// <param name="taskId">The task.</param>
    /// <param name="checkpointFolder">The local backup folder.</param>
    internal static void Remember(string nodeFolder, Guid taskId, string checkpointFolder)
    {
        PrivateFile.CreateFolder(Path.Combine(nodeFolder, "checkpoint-folders"));
        var path = IndexPath(nodeFolder, taskId);
        var folders = File.Exists(path) ? JsonSerializer.Deserialize(File.ReadAllBytes(path), CheckpointJsonContext.Default.StringArray) ?? [] : [];
        if (Array.IndexOf(folders, checkpointFolder) < 0)
        {
            PrivateFile.Write(path, JsonSerializer.SerializeToUtf8Bytes<string[]>([.. folders, checkpointFolder], CheckpointJsonContext.Default.StringArray));
        }
    }

    /// <summary>Purges a deleted task's checkpoint copies before removing its private index.</summary>
    /// <param name="nodeFolder">The private node storage.</param>
    /// <param name="taskId">The explicitly deleted task.</param>
    /// <param name="hostId">The node that owns the copies.</param>
    internal static void Forget(string nodeFolder, Guid taskId, Guid hostId)
    {
        var path = IndexPath(nodeFolder, taskId);
        if (!File.Exists(path))
        {
            return;
        }

        var folders = JsonSerializer.Deserialize(File.ReadAllBytes(path), CheckpointJsonContext.Default.StringArray) ?? [];
        foreach (var folder in folders)
        {
            TurnCheckpoints.Forget(folder, taskId, hostId);
        }

        File.Delete(path);
    }

    /// <summary>Finds one task's private folder index.</summary>
    /// <param name="nodeFolder">The private node storage.</param>
    /// <param name="taskId">The task.</param>
    /// <returns>The index file.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string IndexPath(string nodeFolder, Guid taskId) => Path.Combine(nodeFolder, "checkpoint-folders", $"{taskId:N}.json");
}
