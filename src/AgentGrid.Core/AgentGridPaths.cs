// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core;

/// <summary>Locates the folders AgentGrid keeps its state in.</summary>
internal static class AgentGridPaths
{
    /// <summary>The environment variable that moves all state elsewhere.</summary>
    public const string HomeVariable = "AGENTGRID_HOME";

    /// <summary>Gets the folder that holds all state.</summary>
    public static string Home
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable(HomeVariable);

            // A new Linux account lacks this folder. Without the option its path is empty, and the state would land in the current folder.
            return string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "AgentGrid")
                : Path.GetFullPath(configured);
        }
    }

    /// <summary>Gets the folder owned by the node on this machine.</summary>
    public static string Node => Path.Combine(Home, "node");

    /// <summary>Gets the folder owned by the master application.</summary>
    public static string Master => Path.Combine(Home, "master");
}
