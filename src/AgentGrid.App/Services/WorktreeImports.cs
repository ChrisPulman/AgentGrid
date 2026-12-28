// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using AgentGrid.Engine.Projects;

namespace AgentGrid.App.Services;

/// <summary>Reads existing worktree locations through a bounded, read-only Git command.</summary>
internal static class WorktreeImports
{
    /// <summary>Lists worktrees from an explicitly selected repository.</summary>
    /// <param name="path">The repository.</param>
    /// <param name="origin">The account and project labels.</param>
    /// <param name="token">Cancels Git.</param>
    /// <returns>Read-only workspace records.</returns>
    /// <exception cref="IOException">Git cannot list the repository or exceeds the output limit.</exception>
    internal static async Task<ImportedSession[]> PreviewAsync(string path, SessionImportOrigin origin, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo("git") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        GitInteraction.Configure(start);
        foreach (var argument in new[] { "-C", path, "worktree", "list", "--porcelain", "-z" })
        {
            start.ArgumentList.Add(argument);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        const int timeoutSeconds = 15;
        deadline.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        Process? started;
        try
        {
            started = Process.Start(start);
        }
        catch (Exception exception) when (exception is Win32Exception or IOException)
        {
            throw new IOException("Git could not start.");
        }

        using var process = started ?? throw new IOException("Git could not start.");
        process.StandardInput.Close();
        try
        {
            var output = ReadBoundedAsync(process.StandardOutput, deadline.Token);
            var error = ReadBoundedAsync(process.StandardError, deadline.Token);
            await Task.WhenAll(output, error).ConfigureAwait(false);
            var status = await process.WaitForExitStatusAsync(deadline.Token).ConfigureAwait(false);
            if (status.ExitCode != 0)
            {
                throw new IOException("Git could not list this repository's worktrees.");
            }

            return Parse(await output.ConfigureAwait(false), origin);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new IOException("Git exceeded the worktree preview time limit.");
        }
        finally
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                    // The process exited between the status check and termination.
                }

                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Parses paths as data without running repository hooks or checking out branches.</summary>
    /// <param name="output">The NUL-delimited Git response.</param>
    /// <param name="origin">The explicit labels.</param>
    /// <returns>The existing workspaces.</returns>
    /// <exception cref="IOException">The repository has too many worktrees.</exception>
    internal static ImportedSession[] Parse(string output, SessionImportOrigin origin)
    {
        var result = new List<ImportedSession>();
        foreach (var field in output.Split('\0'))
        {
            const int maximumWorktrees = 200;
            if (!field.StartsWith("worktree ", StringComparison.Ordinal))
            {
                continue;
            }

            if (result.Count >= maximumWorktrees)
            {
                throw new IOException("Choose a repository with at most 200 worktrees.");
            }

            var folder = field["worktree ".Length..];
            result.Add(new(
                SessionImporter.Identity(origin, folder),
                origin.Kind,
                origin.HostId,
                origin.InstallationId,
                origin.Account,
                origin.ProjectId,
                folder,
                folder,
                string.Empty,
                Path.GetFileName(folder),
                "Existing Git worktree. No provider transcript was found or read.",
                new DateTimeOffset(Directory.GetLastWriteTimeUtc(folder)),
                true));
        }

        return [.. result];
    }

    /// <summary>Bounds a Git response while continuing asynchronous pipe reads.</summary>
    /// <param name="reader">One redirected pipe.</param>
    /// <param name="token">The deadline.</param>
    /// <returns>The bounded output.</returns>
    /// <exception cref="IOException">The output exceeds the preview limit.</exception>
    private static async Task<string> ReadBoundedAsync(StreamReader reader, CancellationToken token)
    {
        const int maximum = 64_000;
        var text = new StringBuilder();
        var buffer = new char[4096];
        var oversized = false;
        while (await reader.ReadAsync(buffer, token).ConfigureAwait(false) is var count && count > 0)
        {
            var retained = Math.Min(count, maximum - text.Length);
            _ = text.Append(buffer, 0, retained);
            oversized |= retained < count;
        }

        if (oversized)
        {
            throw new IOException("Git returned too many worktrees for one preview.");
        }

        return text.ToString();
    }
}
