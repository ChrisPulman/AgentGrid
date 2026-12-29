// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;

namespace AgentGrid.Engine.Projects;

/// <summary>Merges the work of an agent into a folder with files that others may have changed meanwhile.</summary>
internal static class Merging
{
    /// <summary>The most files to name in a note.</summary>
    private const int MaxNamed = 30;

    /// <summary>Merges a state into a folder.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="name">A name that no other merge in this repository uses now.</param>
    /// <param name="start">The state the work started from.</param>
    /// <param name="result">The state that the work has led to.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <param name="actor">The actual returned worker, when this merge belongs to a task.</param>
    /// <returns>What changed, in words.</returns>
    internal static async Task<string> MergeAsync(string root, string name, string start, string result, CancellationToken cancellationToken, OriginActor? actor = null)
    {
        var gate = ProjectFolders.Gate(root);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await MergeCoreAsync(root, name, start, result, actor, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <summary>Snapshots, merges and applies returned work while holding the checkout gate.</summary>
    /// <param name="root">The checkout root.</param>
    /// <param name="name">The temporary snapshot name.</param>
    /// <param name="start">The worker's starting state.</param>
    /// <param name="result">The worker's returned state.</param>
    /// <param name="actor">The returned worker.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The merge report.</returns>
    private static async Task<string> MergeCoreAsync(string root, string name, string start, string result, OriginActor? actor, CancellationToken cancellationToken)
    {
        var now = await Snapshot.TakeAsync(root, name, string.Empty, cancellationToken).ConfigureAwait(false);
        var merge = await Git.RunAsync(root, ["merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", $"--merge-base={start}", now, result], cancellationToken).ConfigureAwait(false);
        var fields = merge.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (merge.Code > 1 || fields.Length == 0)
        {
            _ = merge.Require();
        }

        var changed = await Snapshot.ApplyAsync(root, now, fields[0], cancellationToken).ConfigureAwait(false);
        await Snapshot.ForgetAsync(root, name, cancellationToken).ConfigureAwait(false);
        var text = new StringBuilder("Merged into the project: ");
        AppendPaths(text, changed.ConvertAll(static file => file.Path));
        if (fields.Length > 1)
        {
            _ = text.Append(". CONFLICTS, marked in the files: ");
            AppendPaths(text, [.. fields.AsSpan(1)]);
        }

        _ = text.Append('.');
        var attribution = await OriginMerge.RecordAsync(root, start, now, fields[0], [.. fields.AsSpan(1)], actor, cancellationToken).ConfigureAwait(false);
        return text.Append(attribution).ToString();
    }

    /// <summary>Lists files in a sentence.</summary>
    /// <param name="text">The text.</param>
    /// <param name="paths">The files.</param>
    private static void AppendPaths(StringBuilder text, List<string> paths)
    {
        _ = text.AppendJoin(", ", paths.Count > MaxNamed ? paths[..MaxNamed] : paths);
        if (paths.Count > MaxNamed)
        {
            _ = text.Append(CultureInfo.InvariantCulture, $" and {paths.Count - MaxNamed} more");
        }
    }
}
