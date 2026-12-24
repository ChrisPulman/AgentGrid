// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;
using System.Security.Principal;

namespace AgentGrid.Node.Service;

/// <summary>Installs the node as a Windows service.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsServiceInstaller
{
    /// <summary>The name of the service.</summary>
    internal const string ServiceName = "AgentGridNode";

    /// <summary>How long the old service may take to release its program.</summary>
    private const int CopyAttempts = 20;

    /// <summary>Gets the service tool.</summary>
    private static string Tool => Path.Combine(Environment.SystemDirectory, "sc.exe");

    /// <summary>Gets the folder the program is copied to. Only administrators can change it, because the service has high rights.</summary>
    private static string ProgramFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AgentGrid");

    /// <summary>Installs and starts the service.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> InstallAsync(TextWriter output)
    {
        RequireAdministrator();
        _ = await CommandLine.TryRunAsync(Tool, "stop", ServiceName).ConfigureAwait(false);
        var program = await CopyProgramAsync().ConfigureAwait(false);
        using var user = WindowsIdentity.GetCurrent();
        var command = $"\"{program}\" service {user.User!.Value}";
        var (exitCode, _) = await CommandLine.TryRunAsync(Tool, "query", ServiceName).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, exitCode == 0 ? "config" : "create", ServiceName, "binPath=", command, "start=", "auto", "DisplayName=", "AgentGrid Node").ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "description", ServiceName, "Runs AI agents for AgentGrid masters.").ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "failure", ServiceName, "reset=", "86400", "actions=", "restart/5000/restart/30000/restart/60000").ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "start", ServiceName).ConfigureAwait(false);
        await output.WriteLineAsync($"The node is installed as a Windows service for {user.Name}. It runs while that user is signed in, even when the screen is locked.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Stops and removes the service.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> UninstallAsync(TextWriter output)
    {
        RequireAdministrator();
        _ = await CommandLine.TryRunAsync(Tool, "stop", ServiceName).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "delete", ServiceName).ConfigureAwait(false);
        await output.WriteLineAsync($"The node service is removed. The program in {ProgramFolder} and its settings are kept.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Checks for administrator rights.</summary>
    /// <exception cref="UnauthorizedAccessException">The terminal is not elevated.</exception>
    private static void RequireAdministrator()
    {
        if (!Environment.IsPrivilegedProcess)
        {
            throw new UnauthorizedAccessException("Run this command in a terminal that was started as administrator.");
        }
    }

    /// <summary>Copies the program, waiting for a stopping service to let go of it.</summary>
    /// <returns>The copy.</returns>
    private static async Task<string> CopyProgramAsync()
    {
        var target = Path.Combine(ProgramFolder, "agentgrid-node.exe");
        if (string.Equals(target, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
        {
            return target;
        }

        _ = Directory.CreateDirectory(ProgramFolder);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        var attempt = 0;
        while (true)
        {
            attempt++;
            try
            {
                File.Copy(Environment.ProcessPath!, target, overwrite: true);
                return target;
            }
            catch (Exception exception) when (attempt < CopyAttempts && exception is IOException or UnauthorizedAccessException)
            {
                _ = await timer.WaitForNextTickAsync().ConfigureAwait(false);
            }
        }
    }
}
