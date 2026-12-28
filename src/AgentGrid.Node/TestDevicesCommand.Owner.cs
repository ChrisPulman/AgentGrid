// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core;
using AgentGrid.Engine.TestDevices;

namespace AgentGrid.Node;

/// <summary>Provides node-local owner approval for test devices.</summary>
internal static partial class TestDevicesCommand
{
    /// <summary>Runs an owner grant command or a session command.</summary>
    /// <param name="args">Command arguments.</param>
    /// <param name="output">Command output.</param>
    /// <param name="nodeFolder">Optional local node profile.</param>
    /// <returns>The exit status.</returns>
    internal static async Task<int> RunOwnerOrConsoleAsync(string[] args, TextWriter output, string? nodeFolder = null)
    {
        if (args is not ["allow" or "revoke", ..])
        {
            return await RunConsoleAsync(args, output).ConfigureAwait(false);
        }

        if (!ValidOwnerArgs(args))
        {
            await output.WriteLineAsync("Use test-devices allow|revoke [paired-master-name].").ConfigureAwait(false);
            return UsageError;
        }

        try
        {
            DeviceGrants.Set(nodeFolder ?? AgentGridPaths.Node, args.Length == 1 ? string.Empty : args[1], args[0] == "allow");
            await output.WriteLineAsync("Test device authorization updated for the selected Master.").ConfigureAwait(false);
            return 0;
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            await output.WriteLineAsync("Test device authorization failed. Check the local node profile and unique paired Master name.").ConfigureAwait(false);
            return Program.Failure;
        }
    }

    /// <summary>Checks the optional Master selection.</summary>
    /// <param name="args">Owner arguments.</param>
    /// <returns>Whether a unique name or the local default was requested.</returns>
    private static bool ValidOwnerArgs(string[] args) => args.Length == 1 || (args is [_, var name] && !string.IsNullOrWhiteSpace(name));
}
