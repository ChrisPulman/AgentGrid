// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;
using AgentGrid.Engine.Projects;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Creates a retained checkout per bot invocation from an approved source directory.</summary>
internal static class BotWorkspace
{
    /// <summary>Checks a revision exists.</summary>
    private const string Verify = "--verify";

    /// <summary>The command that identifies repository objects and directories.</summary>
    private const string Revision = "rev-parse";

    /// <summary>The immutable committed source.</summary>
    private const string Head = "HEAD^{commit}";

    /// <summary>Validates an exact existing checkout without following user-controlled directory links.</summary>
    /// <param name="root">The absolute project directory approved by the owner.</param>
    /// <param name="token">Stops Git inspection.</param>
    /// <returns>The canonical approved checkout path.</returns>
    /// <exception cref="InvalidOperationException">The path is ambiguous, linked or not a committed checkout root.</exception>
    internal static async Task<string> ValidateAsync(string root, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var full = RequireDirectory(root);
        var actual = await Repository.FindRootAsync(full, token).ConfigureAwait(false);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (actual.Length == 0 || !string.Equals(full, StoragePath.FullName(actual), comparison))
        {
            throw new InvalidOperationException("Choose the exact committed Git checkout approved for this bot.");
        }

        var marker = Path.Combine(full, ".git");
        RequireUnlinked(marker);
        foreach (var option in new[] { "--git-dir", "--git-common-dir" })
        {
            var directory = await Git.ReadAsync(full, [Revision, "--path-format=absolute", option], token).ConfigureAwait(false);
            _ = RequireDirectory(directory);
        }

        _ = await Git.ReadAsync(full, [Revision, Verify, Head], token).ConfigureAwait(false);
        return full;
    }

    /// <summary>Creates an independent working folder and branch while retaining the work for human takeover.</summary>
    /// <param name="root">The owner-approved checkout, revalidated for every invocation.</param>
    /// <param name="botId">The persistent bot identity.</param>
    /// <param name="taskId">The unique invocation identity.</param>
    /// <param name="token">Stops creation before further work.</param>
    /// <returns>The fresh sibling checkout containing committed source files.</returns>
    /// <exception cref="InvalidOperationException">The identities, source or new target are unavailable or changed.</exception>
    internal static async Task<string> CreateAsync(string root, Guid botId, Guid taskId, CancellationToken token)
    {
        if (botId == Guid.Empty || taskId == Guid.Empty)
        {
            throw new InvalidOperationException("A bot invocation needs distinct persistent bot and task identities.");
        }

        var source = await ValidateAsync(root, token).ConfigureAwait(false);
        var head = await Git.ReadAsync(source, [Revision, Verify, Head], token).ConfigureAwait(false);
        var parent = Path.GetDirectoryName(source) ?? throw new InvalidOperationException("The approved checkout needs a parent directory.");
        var target = Path.Combine(parent, $"agentgrid-bot-{botId:N}-{taskId:N}");
        var branch = $"agentgrid/bot-{botId:N}/{taskId:N}";
        if (Path.Exists(target) || new DirectoryInfo(target).LinkTarget is not null)
        {
            throw new InvalidOperationException("This bot invocation already has a workspace. Inspect its history before starting a new invocation.");
        }

        _ = await ValidateAsync(source, token).ConfigureAwait(false);
        if (head != await Git.ReadAsync(source, [Revision, Verify, Head], token).ConfigureAwait(false))
        {
            throw new InvalidOperationException("The approved source changed while preparing the bot. Review it again.");
        }

        _ = await TaskWorktrees.CreateAsync(source, target, branch, head, false, token).ConfigureAwait(false);
        _ = await ValidateAsync(target, token).ConfigureAwait(false);
        return target;
    }

    /// <summary>Requires absolute directory syntax and checks every ancestor.</summary>
    /// <param name="path">The approved directory.</param>
    /// <returns>The normalized path.</returns>
    /// <exception cref="InvalidOperationException">The path is not a physical absolute directory.</exception>
    private static string RequireDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            throw new InvalidOperationException("Choose an absolute local checkout directory for the bot.");
        }

        foreach (var part in path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or "..")
            {
                throw new InvalidOperationException("Bot checkout paths must not contain traversal components.");
            }
        }

        var full = Path.TrimEndingDirectorySeparator(StoragePath.FullName(path));
        for (var current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            RequireUnlinked(current);
            if (!Directory.Exists(current))
            {
                throw new InvalidOperationException("The approved bot checkout no longer exists as a directory.");
            }
        }

        return full;
    }

    /// <summary>Refuses reparse points and symbolic links, including dangling aliases.</summary>
    /// <param name="path">A directory or metadata marker.</param>
    /// <exception cref="InvalidOperationException">The path redirects access.</exception>
    private static void RequireUnlinked(string path)
    {
        if (new FileInfo(path).LinkTarget is not null || (Path.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
        {
            throw new InvalidOperationException("Bot workspace paths and Git metadata must not contain links.");
        }
    }
}
