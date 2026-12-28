// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Security.Cryptography;
using System.Text;

namespace AgentGrid.Engine.Projects;

/// <summary>Reviews and applies individual text hunks without changing working files.</summary>
internal static class ReviewHunks
{
    /// <summary>Limits complete patches retained by the review.</summary>
    private const int MaximumPatch = 400_000;

    /// <summary>Disables Git pathspec interpretation.</summary>
    private const string LiteralPaths = "--literal-pathspecs";

    /// <summary>Selects the staged comparison.</summary>
    private static readonly string[] _staged = ["--cached"];

    /// <summary>Selects reverse application.</summary>
    private static readonly string[] _reverse = ["--reverse"];

    /// <summary>Rejects path syntax that could change the meaning of a review.</summary>
    private static readonly SearchValues<char> _unsafe = SearchValues.Create("\\:*?[]\"\t\r\n\0");

    /// <summary>Lists independently applicable hunks in a regular tracked text file.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="path">The literal repository-relative path.</param>
    /// <param name="staged">Whether to compare HEAD to the index.</param>
    /// <param name="token">Stops file and Git operations.</param>
    /// <returns>The complete reviewed hunks.</returns>
    /// <exception cref="InvalidOperationException">The path or change cannot be reviewed safely.</exception>
    internal static async Task<ReviewHunk[]> ListAsync(string root, string path, bool staged, CancellationToken token)
    {
        var before = await IdentityAsync(root, path, token).ConfigureAwait(false);
        string[] arguments =
        [
            LiteralPaths, "diff", "--no-ext-diff", "--no-textconv", "--no-color", "--no-renames", "--no-relative",
            "--diff-algorithm=myers", "--no-indent-heuristic", "--unified=3", "--src-prefix=a/", "--dst-prefix=b/",
        ];
        var result = await Git.RunAsync(root, [.. arguments, .. staged ? _staged : Array.Empty<string>(), "--", path], token).ConfigureAwait(false);
        var patch = result.Require();
        if (patch.Length > MaximumPatch)
        {
            throw new InvalidOperationException("The file diff is too large for a complete hunk review.");
        }

        if (before != await IdentityAsync(root, path, token).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The file changed while its hunks were being reviewed. Refresh the review.");
        }

        return patch.Length == 0 ? [] : Parse(path, staged, before, patch);
    }

    /// <summary>Stages or unstages precisely a currently reviewed hunk.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="hunk">The unchanged review returned by <see cref="ListAsync"/>.</param>
    /// <param name="token">Stops file and Git operations.</param>
    /// <returns>A task completing after Git updates the index.</returns>
    /// <exception cref="InvalidOperationException">The review is stale, modified, or unsupported.</exception>
    internal static async Task ApplyAsync(string root, ReviewHunk hunk, CancellationToken token)
    {
        var current = await ListAsync(root, hunk.Path, hunk.Staged, token).ConfigureAwait(false);
        if (Array.IndexOf(current, hunk) < 0)
        {
            throw new InvalidOperationException("The hunk or file changed. Refresh the review before applying it.");
        }

        var directory = Directory.CreateTempSubdirectory();
        var patch = System.IO.Path.Combine(directory.FullName, "review.patch");
        try
        {
            await File.WriteAllTextAsync(patch, hunk.Patch, new UTF8Encoding(false), token).ConfigureAwait(false);
            string[] arguments = ["apply", "--cached", "--whitespace=nowarn", .. hunk.Staged ? _reverse : Array.Empty<string>()];
            _ = await Git.ReadAsync(root, [.. arguments, "--check", "--", patch], token).ConfigureAwait(false);
            if (hunk.Identity != await IdentityAsync(root, hunk.Path, token).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The file changed. Refresh the review before applying it.");
            }

            _ = await Git.ReadAsync(root, [.. arguments, "--", patch], token).ConfigureAwait(false);
        }
        finally
        {
            File.Delete(patch);
            directory.Delete();
        }
    }

    /// <summary>Splits a complete ordinary text diff into exact individual patches.</summary>
    /// <param name="path">The reviewed path.</param>
    /// <param name="staged">The comparison direction.</param>
    /// <param name="identity">The captured complete file identity.</param>
    /// <param name="patch">The complete Git diff.</param>
    /// <returns>The independently applicable hunks.</returns>
    /// <exception cref="InvalidOperationException">The patch uses unsupported file operations.</exception>
    private static ReviewHunk[] Parse(string path, bool staged, string identity, string patch)
    {
        var first = patch.IndexOf("\n@@ ", StringComparison.Ordinal);
        if (first < 0
            || !patch[..first].Replace("\t\n", "\n", StringComparison.Ordinal).TrimEnd('\t').Contains($"\n--- a/{path}\n+++ b/{path}", StringComparison.Ordinal)
            || patch[..first].Contains(" mode ", StringComparison.Ordinal) || patch.Contains("\ndiff --git ", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only modified regular text files support individual hunks.");
        }

        var header = patch[..(first + 1)];
        var hunks = new List<ReviewHunk>();
        var start = first + 1;
        while (start < patch.Length)
        {
            var next = patch.IndexOf("\n@@ ", start, StringComparison.Ordinal);
            var end = next < 0 ? patch.Length : next + 1;
            var titleEnd = patch.IndexOf('\n', start);
            hunks.Add(new(path, patch[start..titleEnd], header + patch[start..end], staged, identity));
            start = end;
        }

        return [.. hunks];
    }

    /// <summary>Captures all same-file state, including changes outside the selected hunk.</summary>
    /// <param name="root">The repository root.</param>
    /// <param name="path">The literal repository-relative path.</param>
    /// <param name="token">Stops file and Git operations.</param>
    /// <returns>A digest tied to this checkout and its complete file state.</returns>
    /// <exception cref="InvalidOperationException">The path is not a regular tracked file.</exception>
    private static async Task<string> IdentityAsync(string root, string path, CancellationToken token)
    {
        ValidatePath(path);
        var fullRoot = System.IO.Path.GetFullPath(root);
        var location = fullRoot;
        foreach (var part in path.Split('/'))
        {
            location = System.IO.Path.Combine(location, part);
            if (!System.IO.Path.Exists(location) || (File.GetAttributes(location) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException("Only existing regular tracked files support individual hunks.");
            }
        }

        var head = await Git.ReadAsync(root, ["rev-parse", "HEAD"], token).ConfigureAwait(false);
        var baseline = await Git.ReadAsync(root, [LiteralPaths, "ls-tree", "-z", "HEAD", "--", path], token).ConfigureAwait(false);
        var index = await Git.ReadAsync(root, [LiteralPaths, "ls-files", "--stage", "-z", "--", path], token).ConfigureAwait(false);
        ValidateEntries(path, baseline, index);

        await using var file = File.OpenRead(location);
        var content = Convert.ToHexString(await SHA256.HashDataAsync(file, token).ConfigureAwait(false));
        var identity = $"{fullRoot}\0{head}\0{baseline}\0{index}\0{content}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    /// <summary>Requires a literal normalized repository-relative path.</summary>
    /// <param name="path">The supplied path.</param>
    /// <exception cref="InvalidOperationException">The path is ambiguous or unsafe.</exception>
    private static void ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || System.IO.Path.IsPathRooted(path) || path.AsSpan().ContainsAny(_unsafe))
        {
            throw new InvalidOperationException("Choose a literal repository-relative file path.");
        }

        foreach (var part in path.Split('/'))
        {
            if (part.Length == 0 || part is "." or ".." or ".git")
            {
                throw new InvalidOperationException("Choose a literal repository-relative file path.");
            }
        }
    }

    /// <summary>Requires one ordinary unconflicted tracked entry in both trees.</summary>
    /// <param name="path">The reviewed literal path.</param>
    /// <param name="baseline">The HEAD tree entry.</param>
    /// <param name="index">The index entry.</param>
    /// <exception cref="InvalidOperationException">The entries use unsupported file operations.</exception>
    private static void ValidateEntries(string path, string baseline, string index)
    {
        if ((!baseline.StartsWith("100644 blob ", StringComparison.Ordinal) && !baseline.StartsWith("100755 blob ", StringComparison.Ordinal))
            || (!index.StartsWith("100644 ", StringComparison.Ordinal) && !index.StartsWith("100755 ", StringComparison.Ordinal))
            || !index.EndsWith($" 0\t{path}\0", StringComparison.Ordinal) || index.AsSpan().Count('\0') != 1
            || !baseline.EndsWith($"\t{path}\0", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only unconflicted files tracked in HEAD and the index support individual hunks.");
        }
    }
}
