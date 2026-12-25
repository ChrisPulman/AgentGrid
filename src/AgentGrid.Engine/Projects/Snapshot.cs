// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Projects;

/// <summary>Records the files of a folder as a commit that no branch contains. Nothing the user prepared changes.</summary>
internal static class Snapshot
{
    /// <summary>The start of the names under which snapshots are kept.</summary>
    internal const string Prefix = "refs/agentgrid/";

    /// <summary>Records the files of a folder and keeps the snapshot.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="name">The name to keep the snapshot under.</param>
    /// <param name="parent">The commit the snapshot follows, or an empty string for the current one.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The commit.</returns>
    internal static async Task<string> TakeAsync(string root, string name, string parent, CancellationToken cancellationToken)
    {
        var commit = await RecordAsync(root, parent, cancellationToken).ConfigureAwait(false);
        _ = await Git.ReadAsync(root, ["update-ref", Prefix + name, commit], cancellationToken).ConfigureAwait(false);
        return commit;
    }

    /// <summary>Records the files of a folder for a moment. Git removes the snapshot some day, as nothing refers to it.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="parent">The commit the snapshot follows, or an empty string for the current one.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The commit.</returns>
    internal static async Task<string> RecordAsync(string root, string parent, CancellationToken cancellationToken)
    {
        var index = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            // The user's own index knows which files are unchanged, which saves reading all of them.
            var files = (await Git.ReadAsync(root, ["rev-parse", "--git-path", "index", "--git-path", "shallow"], cancellationToken).ConfigureAwait(false)).Split('\n');
            var own = Path.Combine(root, files[0]);
            if (File.Exists(own))
            {
                File.Copy(own, index, overwrite: true);
            }

            _ = await Git.BuildAsync(root, index, ["-c", "core.safecrlf=false", "add", "--all", "--", "."], cancellationToken).ConfigureAwait(false);
            var tree = await Git.BuildAsync(root, index, ["write-tree"], cancellationToken).ConfigureAwait(false);
            var previous = parent.Length > 0 ? parent : await FindHeadAsync(root, cancellationToken).ConfigureAwait(false);

            // Another host could not take over a history that is cut off.
            previous = File.Exists(Path.Combine(root, files[1])) ? string.Empty : previous;
            string[] parents = previous.Length > 0 ? ["-p", previous] : [];
            return await Git.BuildAsync(root, index, ["commit-tree", tree, .. parents, "-m", "AgentGrid snapshot"], cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(index);
        }
    }

    /// <summary>Forgets a snapshot.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="name">The name it is kept under.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>A task that ends when it is forgotten.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static Task ForgetAsync(string root, string name, CancellationToken cancellationToken) =>
        Git.RunAsync(root, ["update-ref", "-d", Prefix + name], cancellationToken);

    /// <summary>Finds the current commit.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The commit, or an empty string when there is none yet.</returns>
    internal static async Task<string> FindHeadAsync(string root, CancellationToken cancellationToken)
    {
        var result = await Git.RunAsync(root, ["rev-parse", "--verify", "--quiet", "HEAD^{commit}"], cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? result.Output.Trim() : string.Empty;
    }

    /// <summary>Changes the files of a folder from one snapshot to another. The user's index stays as it is.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="from">The state of the folder now.</param>
    /// <param name="to">The state to reach.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The files that changed.</returns>
    internal static async Task<List<ChangedFile>> ApplyAsync(string root, string from, string to, CancellationToken cancellationToken)
    {
        var files = await CompareAsync(root, from, to, cancellationToken).ConfigureAwait(false);
        var written = new List<string>(files.Count);
        foreach (var file in files)
        {
            if (file.Kind == ChangeKind.Deleted)
            {
                File.Delete(Path.Combine(root, file.Path));
            }
            else
            {
                written.Add(file.Path);
            }
        }

        if (written.Count > 0)
        {
            using var paths = new PathList(written);
            _ = await Git.ReadAsync(root, ["restore", $"--source={to}", "--worktree", .. paths.Arguments], cancellationToken).ConfigureAwait(false);
        }

        return files;
    }

    /// <summary>Lists the files that differ between two states.</summary>
    /// <param name="root">The top folder of the repository.</param>
    /// <param name="from">The first state.</param>
    /// <param name="to">The second state.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The files.</returns>
    internal static async Task<List<ChangedFile>> CompareAsync(string root, string from, string to, CancellationToken cancellationToken)
    {
        var output = await Git.ReadAsync(root, ["diff-tree", "-r", "-z", "--no-renames", "--name-status", from, to], cancellationToken).ConfigureAwait(false);
        var fields = output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        const int Pair = 2;
        var files = new List<ChangedFile>(fields.Length / Pair);
        for (var index = 0; index + 1 < fields.Length; index += Pair)
        {
            files.Add(new(fields[index + 1], fields[index][0] switch
            {
                'A' => ChangeKind.Added,
                'D' => ChangeKind.Deleted,
                _ => ChangeKind.Modified,
            }));
        }

        return files;
    }
}
