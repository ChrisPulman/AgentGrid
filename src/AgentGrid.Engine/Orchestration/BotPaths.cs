// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Protects retained bot workspaces from another Master's ordinary project operations.</summary>
internal static class BotPaths
{
    /// <summary>Requires ownership when a path names a registered bot workspace or a child of it.</summary>
    /// <param name="registry">Host-owned bot registry.</param>
    /// <param name="master">Authenticated credential hash.</param>
    /// <param name="path">Local path supplied by the caller.</param>
    /// <exception cref="UnauthorizedAccessException">The path belongs to a different Master.</exception>
    internal static void Require(BotRegistry registry, string master, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var literal = Path.GetFullPath(path);
        var resolved = Resolve(literal);
        foreach (var entry in registry.Load())
        {
            if (!string.IsNullOrEmpty(master) && Secrets.AreEqual(master, entry.Owner))
            {
                continue;
            }

            var prefix = $"agentgrid-bot-{entry.Definition.Id:N}-";
            if (InBotFolder(literal, prefix) || InBotFolder(resolved, prefix))
            {
                throw new UnauthorizedAccessException("This checkout is reserved for another Master's bot.");
            }

            foreach (var run in entry.Runs)
            {
                var workspace = Path.GetFullPath(run.Workspace);
                if (Inside(literal, workspace) || Inside(resolved, Resolve(workspace)))
                {
                    throw new UnauthorizedAccessException("This workspace belongs to another Master's bot run.");
                }
            }
        }
    }

    /// <summary>Protects generated worktrees even after older history rows expire.</summary>
    /// <param name="path">The requested path.</param>
    /// <param name="prefix">An owner's reserved bot checkout prefix.</param>
    /// <returns>Whether any directory belongs to the reserved namespace.</returns>
    private static bool InBotFolder(string path, string prefix)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (Path.GetFileName(current).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Compares path components without confusing sibling names.</summary>
    /// <param name="path">Requested path.</param>
    /// <param name="folder">Retained workspace.</param>
    /// <returns>Whether the path is the root or a descendant.</returns>
    private static bool Inside(string path, string folder)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        folder = Path.TrimEndingDirectorySeparator(folder);
        path = Path.TrimEndingDirectorySeparator(path);
        return path.Equals(folder, comparison) || path.StartsWith($"{folder}{Path.DirectorySeparatorChar}", comparison);
    }

    /// <summary>Resolves links along existing path components and retains any missing suffix.</summary>
    /// <param name="path">Absolute lexical path.</param>
    /// <returns>The physical path of the requested entry.</returns>
    /// <exception cref="IOException">A linked component cannot be resolved.</exception>
    private static string Resolve(string path)
    {
        var root = Path.GetPathRoot(path)!;
        var current = root;
        foreach (var component in path[root.Length..].Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (component.Length == 0)
            {
                continue;
            }

            current = Path.Combine(current, component);
            FileSystemInfo entry = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (entry.LinkTarget is not null)
            {
                current = entry.ResolveLinkTarget(returnFinalTarget: true)?.FullName
                    ?? throw new IOException("A bot workspace path could not be resolved safely.");
            }
        }

        return Path.GetFullPath(current);
    }
}
