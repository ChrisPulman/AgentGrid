// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AgentGrid.Core.Contracts;

namespace AgentGrid.App.Services;

/// <summary>Previews explicitly chosen session roots with fixed limits and no automatic background scan.</summary>
internal static class SessionImporter
{
    /// <summary>The most records in a source transcript.</summary>
    internal const int MaximumLines = 20_000;

    /// <summary>The most files in one preview.</summary>
    private const int MaximumFiles = 200;

    /// <summary>The largest preview across all source files.</summary>
    private const long MaximumPreviewBytes = 32 * 1024 * 1024;

    /// <summary>The deepest history date hierarchy.</summary>
    private const int MaximumDepth = 8;

    /// <summary>The largest source file.</summary>
    private const long MaximumBytes = 8 * 1024 * 1024;

    /// <summary>Previews JSONL files or Git worktrees without retaining them.</summary>
    /// <param name="source">The explicitly selected source on this computer.</param>
    /// <param name="origin">The account and project assigned by the user.</param>
    /// <param name="token">Cancels the preview.</param>
    /// <returns>Bounded previews.</returns>
    /// <exception cref="IOException">The source is invalid or exceeds a limit.</exception>
    internal static async Task<ImportedSession[]> PreviewAsync(string source, SessionImportOrigin origin, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var path = AgentGrid.Core.Security.StoragePath.FullName(source);
        RequireUnlinked(path);
        if (Directory.Exists(path) && (File.Exists(Path.Combine(path, ".git")) || Directory.Exists(Path.Combine(path, ".git"))))
        {
            return await WorktreeImports.PreviewAsync(path, origin, token).ConfigureAwait(false);
        }

        RequireSupported(origin.Kind);
        var files = Sources(path);
        var result = new List<ImportedSession>();
        long total = 0;
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            RequireUnlinked(file);
            total += new FileInfo(file).Length;
            if (new FileInfo(file).Length > MaximumBytes || total > MaximumPreviewBytes)
            {
                throw new IOException("The import exceeds 8 MiB per file or 32 MiB per preview. Choose a smaller export.");
            }

            if (await SessionTranscriptReader.ReadAsync(file, origin, token).ConfigureAwait(false) is { } session)
            {
                result.Add(session);
            }
        }

        return [.. result];
    }

    /// <summary>Creates a stable identity scoped to host, account and project.</summary>
    /// <param name="origin">The explicit account.</param>
    /// <param name="source">The native session or worktree path.</param>
    /// <returns>A stable key without storing credentials.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Identity(SessionImportOrigin origin, string source) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{origin.HostId:N}|{origin.InstallationId}|{origin.ProjectId:N}|{origin.Kind}|{source}")));

    /// <summary>Rejects linked paths before touching their content.</summary>
    /// <param name="path">The candidate source.</param>
    /// <exception cref="IOException">A directory or source is linked.</exception>
    internal static void RequireUnlinked(string path)
    {
        for (var current = new FileInfo(path).FullName; current is not null; current = Path.GetDirectoryName(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Choose an original source path. Linked session sources are not imported.");
            }
        }
    }

    /// <summary>Accepts transcript formats whose visible message shape is supported.</summary>
    /// <param name="kind">The selected account type.</param>
    /// <exception cref="IOException">The selected provider has no supported transcript parser.</exception>
    private static void RequireSupported(AgentKind kind)
    {
        if (kind is not (AgentKind.Claude or AgentKind.Codex))
        {
            throw new IOException("Choose a Claude Code or Codex account for JSONL imports. Other accounts can preview Git worktrees.");
        }
    }

    /// <summary>Enumerates a bounded history root without following directory links.</summary>
    /// <param name="path">One JSONL file or its history root.</param>
    /// <returns>The sources.</returns>
    /// <exception cref="IOException">The file format or source count is unsupported.</exception>
    private static string[] Sources(string path)
    {
        if (File.Exists(path))
        {
            return Path.GetExtension(path).Equals(".jsonl", StringComparison.OrdinalIgnoreCase)
                ? [path]
                : throw new IOException("Choose a JSONL transcript or an existing Git worktree.");
        }

        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false, MaxRecursionDepth = MaximumDepth };
        var files = new List<string>();
        foreach (var file in Directory.EnumerateFiles(path, "*.jsonl", options))
        {
            if (files.Count >= MaximumFiles)
            {
                throw new IOException("Choose a folder containing at most 200 transcript files.");
            }

            files.Add(file);
        }

        return [.. files];
    }
}
