// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace AgentGrid.Engine.Projects;

/// <summary>Reads bounded comparisons without invoking external diffs or text conversion.</summary>
internal static class ReviewComparisons
{
    /// <summary>The maximum bytes returned by an individual preview command or file.</summary>
    private const int Limit = 4_000_000;

    /// <summary>The revision resolution command.</summary>
    private const string RevParse = "rev-parse";

    /// <summary>The visible abbreviated commit length.</summary>
    private const int ShortHashLength = 7;

    /// <summary>Options shared by every diff.</summary>
    private static readonly string[] _diff = ["diff", "--no-ext-diff", "--no-textconv", "--no-color", "--no-renames", "--ignore-submodules=none"];

    /// <summary>Rejects path traversal, platform aliases and symbolic links.</summary>
    /// <param name="root">The root.</param>
    /// <param name="path">The path.</param>
    /// <param name="checkLinks">Whether to inspect local links.</param>
    /// <returns>The bounded result.</returns>
    /// <exception cref="InvalidOperationException">The preview is unsafe, stale or too large.</exception>
    internal static string SafePath(string root, string path, bool checkLinks = true)
    {
        if (IsUnsafePath(path))
        {
            throw new InvalidOperationException("The preview path is unsafe.");
        }

        var current = root;
        foreach (var part in path.Split('/'))
        {
            if (part is "" or "." or ".." || part.Equals(".git", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The preview path is unsafe.");
            }

            current = Path.Combine(current, part);
            if (checkLinks && IsLink(current))
            {
                throw new InvalidOperationException("Links cannot be previewed.");
            }
        }

        return current;
    }

    /// <summary>Reads up to 300 commits including merge edges, refs, authors and dates.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The graph.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<string> GraphAsync(string root, CancellationToken token) =>
        TextAsync(root, ["log", "--graph", "--all", "--decorate=short", "--date=short", "--format=%h %d %s | %an | %ad", "-300", "--"], token);

    /// <summary>Resolves both sides before reading a complete patch.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="baseRef">A commit, tag or branch.</param>
    /// <param name="working">Whether to include tracked local edits.</param>
    /// <param name="ignoreWhitespace">Whether whitespace should be ignored in the text patch.</param>
    /// <param name="token">Stops Git.</param>
    /// <returns>The pinned comparison.</returns>
    /// <exception cref="InvalidOperationException">The reference or preview is unsafe or too large.</exception>
    internal static async Task<ReviewComparison> CompareAsync(string root, string baseRef, bool working, bool ignoreWhitespace, CancellationToken token)
    {
        root = Path.GetFullPath(root);
        var revision = (await TextAsync(root, [RevParse, "--verify", "--end-of-options", $"{baseRef}^{{commit}}"], token).ConfigureAwait(false)).Trim();
        var head = (await TextAsync(root, [RevParse, "--verify", "HEAD^{commit}"], token).ConfigureAwait(false)).Trim();
        var state = working ? await StateAsync(root, revision, token).ConfigureAwait(false) : string.Empty;
        string[] sides = working ? [revision] : [revision, head];
        var names = await TextAsync(root, [.. _diff, "--name-only", "-z", .. sides, "--"], token).ConfigureAwait(false);
        var paths = names.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var fileStates = await CaptureFilesAsync(root, paths, working, token).ConfigureAwait(false);

        string[] whitespace = ignoreWhitespace ? ["--ignore-all-space"] : [];
        var patch = await TextAsync(root, [.. _diff, .. whitespace, .. sides, "--"], token).ConfigureAwait(false);
        var result = new ReviewComparison
        {
            Root = root,
            Base = revision,
            Head = head,
            Working = working,
            State = state,
            FileStates = fileStates,
            Label = $"{baseRef} ({revision[..ShortHashLength]}) → {(working ? "working tree" : $"HEAD ({head[..ShortHashLength]})")}",
            Patch = patch,
            Paths = paths,
        };
        await RequireCurrentAsync(root, result, token).ConfigureAwait(false);
        return result;
    }

    /// <summary>Reads exact bounded bytes from the resolved objects or unchanged worktree.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="comparison">The pinned comparison.</param>
    /// <param name="path">One literal changed path.</param>
    /// <param name="token">Stops Git and file reads.</param>
    /// <returns>Both file versions.</returns>
    /// <exception cref="InvalidOperationException">The preview is stale, unsafe or too large.</exception>
    internal static async Task<ReviewComparisonPair> PairAsync(string root, ReviewComparison comparison, string path, CancellationToken token)
    {
        root = Path.GetFullPath(root);
        var local = SafePath(root, path);
        if (!string.Equals(root, comparison.Root, StringComparison.Ordinal) || !comparison.Paths.Contains(path, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Choose a path from this comparison.");
        }

        await RequireCurrentAsync(root, comparison, token).ConfigureAwait(false);
        var before = await BlobAsync(root, comparison.Base, path, token).ConfigureAwait(false);
        byte[]? after;
        if (comparison.Working)
        {
            after = File.Exists(local) ? await ReadAsync(File.OpenRead(local), token).ConfigureAwait(false) : null;
            var identity = after is null ? string.Empty : Convert.ToHexString(SHA256.HashData(after));
            if (!comparison.FileStates.TryGetValue(path, out var expected) || identity != expected)
            {
                throw new InvalidOperationException("The file changed. Refresh the comparison.");
            }

            _ = SafePath(root, path);
        }
        else
        {
            after = await BlobAsync(root, comparison.Head, path, token).ConfigureAwait(false);
        }

        await RequireCurrentAsync(root, comparison, token).ConfigureAwait(false);
        return new() { Before = before, After = after };
    }

    /// <summary>Captures bounded raw identities only for a working comparison.</summary>
    /// <param name="root">The repository.</param>
    /// <param name="paths">Changed literal paths.</param>
    /// <param name="working">Whether local file bytes are required.</param>
    /// <param name="token">Stops file reads.</param>
    /// <returns>Raw byte identities indexed by path.</returns>
    /// <exception cref="InvalidOperationException">The aggregate preview is too large.</exception>
    private static async Task<Dictionary<string, string>> CaptureFilesAsync(string root, string[] paths, bool working, CancellationToken token)
    {
        Dictionary<string, string> states = [];
        long previewBytes = 0;
        foreach (var path in paths)
        {
            var local = SafePath(root, path, working);
            if (!working)
            {
                continue;
            }

            var bytes = File.Exists(local) ? await ReadAsync(File.OpenRead(local), token).ConfigureAwait(false) : null;
            previewBytes += bytes?.Length ?? 0;
            if (previewBytes > Limit)
            {
                throw new InvalidOperationException("The working preview is too large (maximum 4 MB total).");
            }

            states[path] = bytes is null ? string.Empty : Convert.ToHexString(SHA256.HashData(bytes));
        }

        return states;
    }

    /// <summary>Reads a regular Git blob without decoding it.</summary>
    /// <param name="root">The root.</param>
    /// <param name="revision">The revision.</param>
    /// <param name="path">The path.</param>
    /// <param name="token">The token.</param>
    /// <returns>The bounded result.</returns>
    /// <exception cref="InvalidOperationException">The preview is unsafe, stale or too large.</exception>
    private static async Task<byte[]?> BlobAsync(string root, string revision, string path, CancellationToken token)
    {
        var entry = await TextAsync(root, ["ls-tree", "-z", revision, "--", $":(literal){path}"], token).ConfigureAwait(false);
        if (entry.Length == 0)
        {
            return null;
        }

        var metadata = entry[..entry.IndexOf('\t')].Split(' ');
        if (metadata[0] is not ("100644" or "100755") || metadata[1] != "blob")
        {
            throw new InvalidOperationException("Only regular files can be previewed.");
        }

        return await RunAsync(root, ["cat-file", "blob", metadata[2]], token).ConfigureAwait(false);
    }

    /// <summary>Checks path syntax independently of local file state.</summary>
    /// <param name="path">The relative path.</param>
    /// <returns>Whether the path may escape or alias a local file.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsUnsafePath(string path) => string.IsNullOrEmpty(path) || path.Contains('\\') || path.Contains(':') || Path.IsPathRooted(path);

    /// <summary>Detects local symbolic links and reparse points.</summary>
    /// <param name="path">The local path.</param>
    /// <returns>Whether the path redirects access.</returns>
    private static bool IsLink(string path)
    {
        if (new FileInfo(path).LinkTarget is not null)
        {
            return true;
        }

        return (File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }

    /// <summary>Ensures a local preview still describes the same repository state.</summary>
    /// <param name="root">The root.</param>
    /// <param name="comparison">The comparison.</param>
    /// <param name="token">The token.</param>
    /// <returns>The bounded result.</returns>
    /// <exception cref="InvalidOperationException">The preview is unsafe, stale or too large.</exception>
    private static async Task RequireCurrentAsync(string root, ReviewComparison comparison, CancellationToken token)
    {
        if (comparison.Working
            && ((await TextAsync(root, [RevParse, "HEAD"], token).ConfigureAwait(false)).Trim() != comparison.Head
                || await StateAsync(root, comparison.Base, token).ConfigureAwait(false) != comparison.State))
        {
            throw new InvalidOperationException("The working tree changed. Refresh the comparison.");
        }
    }

    /// <summary>Captures all tracked edits including binary changes.</summary>
    /// <param name="root">The root.</param>
    /// <param name="revision">The revision.</param>
    /// <param name="token">The token.</param>
    /// <returns>The bounded result.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<string> StateAsync(string root, string revision, CancellationToken token) => TextAsync(root, [.. _diff, "--binary", "--full-index", revision, "--"], token);

    /// <summary>Decodes bounded command output.</summary>
    /// <param name="root">The root.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="token">The token.</param>
    /// <returns>The bounded result.</returns>
    private static async Task<string> TextAsync(string root, string[] arguments, CancellationToken token) => Encoding.UTF8.GetString(await RunAsync(root, arguments, token).ConfigureAwait(false));

    /// <summary>Runs Git with bounded raw output and deterministic noninteractive settings.</summary>
    /// <param name="root">The root.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="token">The token.</param>
    /// <returns>The bounded result.</returns>
    /// <exception cref="InvalidOperationException">The preview is unsafe, stale or too large.</exception>
    private static async Task<byte[]> RunAsync(string root, string[] arguments, CancellationToken token)
    {
        var start = new ProcessStartInfo("git", ["--no-pager", "-c", "core.quotepath=false", "-c", "color.ui=false", .. arguments])
        {
            WorkingDirectory = root,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_COMMON_DIR", "GIT_INDEX_FILE", "GIT_EXTERNAL_DIFF" })
        {
            _ = start.Environment.Remove(name);
        }

        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Git could not start.");
        try
        {
            var error = ReadAsync(process.StandardError.BaseStream, token);
            var output = await ReadAsync(process.StandardOutput.BaseStream, token).ConfigureAwait(false);
            var problem = await error.ConfigureAwait(false);
            var status = await process.WaitForExitStatusAsync(token).ConfigureAwait(false);
            if (status.ExitCode != 0)
            {
                throw new InvalidOperationException(Encoding.UTF8.GetString(problem));
            }

            return output;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
    }

    /// <summary>Reads and disposes a stream with a strict allocation bound.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="token">The token.</param>
    /// <returns>The bounded result.</returns>
    /// <exception cref="InvalidOperationException">The preview is unsafe, stale or too large.</exception>
    private static async Task<byte[]> ReadAsync(Stream stream, CancellationToken token)
    {
        await using (stream)
        {
            await using var result = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
            {
                if (result.Length + read > Limit)
                {
                    throw new InvalidOperationException("The preview is too large (maximum 4 MB per file or command).");
                }

                await result.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            }

            return result.ToArray();
        }
    }
}
