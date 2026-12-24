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

    /// <summary>The name that people see in the lists of services and firewall rules.</summary>
    private const string DisplayName = "AgentGrid Node";

    /// <summary>How long the old service may take to release its program.</summary>
    private const int CopyAttempts = 20;

    /// <summary>Gets the service tool.</summary>
    private static string Tool => Path.Combine(Environment.SystemDirectory, "sc.exe");

    /// <summary>Gets the folder the program is copied to. Only administrators can change it, because the service has high rights.</summary>
    private static string ProgramFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "AgentGrid");

    /// <summary>Installs and starts the service. Windows asks for the rights of an administrator when they are missing.</summary>
    /// <param name="userSid">The user whose agents the service runs, or an empty string for the current one.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> InstallAsync(string userSid, TextWriter output)
    {
        using var current = WindowsIdentity.GetCurrent();
        var user = new SecurityIdentifier(userSid.Length > 0 ? userSid : current.User!.Value);
        if (!Environment.IsPrivilegedProcess)
        {
            // An administrator with another account may confirm, so the user is named here.
            return await Elevation.RunAsync($"install {user.Value}", output).ConfigureAwait(false);
        }

        _ = await CommandLine.TryRunAsync(Tool, "stop", ServiceName).ConfigureAwait(false);
        var program = await CopyProgramAsync().ConfigureAwait(false);
        var command = $"\"{program}\" service {user.Value}";
        var (exitCode, _) = await CommandLine.TryRunAsync(Tool, "query", ServiceName).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, exitCode == 0 ? "config" : "create", ServiceName, "binPath=", command, "start=", "auto", "DisplayName=", DisplayName).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "description", ServiceName, "Runs AI agents for AgentGrid masters.").ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "failure", ServiceName, "reset=", "86400", "actions=", "restart/5000/restart/30000/restart/60000").ConfigureAwait(false);
        await WindowsFirewall.AllowAsync(DisplayName, program).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "start", ServiceName).ConfigureAwait(false);
        var name = user.Translate(typeof(NTAccount)).Value;
        await output.WriteLineAsync($"The node is installed as a Windows service for {name}. It starts with Windows, also before that user signs in.").ConfigureAwait(false);
        await output.WriteLineAsync("Windows Firewall lets private networks reach it. It accepts them once other computers may connect.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Stops and removes the service.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> UninstallAsync(TextWriter output)
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return await Elevation.RunAsync("uninstall", output).ConfigureAwait(false);
        }

        _ = await CommandLine.TryRunAsync(Tool, "stop", ServiceName).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, "delete", ServiceName).ConfigureAwait(false);
        await WindowsFirewall.RemoveAsync(DisplayName).ConfigureAwait(false);
        await output.WriteLineAsync($"The node service is removed. The program in {ProgramFolder} and its settings are kept.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Checks whether the service is there.</summary>
    /// <returns>Whether it is.</returns>
    internal static async Task<bool> IsInstalledAsync() => (await CommandLine.TryRunAsync(Tool, "query", ServiceName).ConfigureAwait(false)).ExitCode == 0;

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
