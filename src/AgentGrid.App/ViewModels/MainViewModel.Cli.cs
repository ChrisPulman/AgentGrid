// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.App.ViewModels;

/// <summary>Creates terminal launchers for the original computer.</summary>
internal sealed partial class MainViewModel
{
    /// <summary>Opens a terminal-only launcher on a project computer.</summary>
    /// <param name="id">Computer identity.</param>
    /// <param name="folder">Pinned project path.</param>
    /// <returns>The launcher when connected.</returns>
    internal CliViewModel? Programs(Guid id, string folder)
    {
        if (FindHost(id) is { IsOnline: true } host)
        {
            return new(_store.Folder, host.Link, folder, host.Name);
        }

        Error = "Connect the project computer before opening CLI profiles.";
        return null;
    }

    /// <summary>Checks the selected session before requesting a node-side handoff.</summary>
    /// <param name="thread">The finished chat.</param>
    /// <returns>The native launcher for a supported local installation.</returns>
    internal CliViewModel? Handoff(ThreadViewModel thread)
    {
        if (!thread.IsActive && thread.Leader is { } leader && Guid.TryParseExact(thread.Session, "D", out _)
            && FindHost(leader.HostId) is { IsOnline: true } host)
        {
            var folder = thread.Project?.FindFolder(leader.HostId) is { Length: > 0 } path ? path : leader.WorkingDirectory;
            foreach (var node in host.Nodes)
            {
                if (folder.Length > 0 && Supported(node, leader))
                {
                    return new(_store.Folder, host.Link, folder, host.Name, thread);
                }
            }
        }

        Error = "Handoff needs a finished Codex or Claude Code chat with a native session ID and its original connected project computer.";
        return null;
    }

    /// <summary>Checks for a local provider with native resume.</summary>
    /// <param name="node">Installation to examine.</param>
    /// <param name="leader">Original account.</param>
    /// <returns>Whether native resume is supported.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static bool Supported(NodeViewModel node, NodeProfile leader) =>
        node.InstallationId == leader.InstallationId && node.Agent is { IsHosted: false, Kind: AgentKind.Codex or AgentKind.Claude };
}
