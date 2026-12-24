// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

namespace AgentGrid.Node.Service;

/// <summary>Installs the node as a systemd user service, so that it runs with the user's own agent accounts.</summary>
internal static class SystemdInstaller
{
    /// <summary>The name of the unit.</summary>
    private const string UnitName = "agentgrid-node.service";

    /// <summary>The service tool.</summary>
    private const string Tool = "systemctl";

    /// <summary>Selects the user's own services.</summary>
    private const string UserScope = "--user";

    /// <summary>Gets the unit file.</summary>
    private static string UnitPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".config",
        "systemd",
        "user",
        UnitName);

    /// <summary>Installs and starts the service.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> InstallAsync(TextWriter output)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(UnitPath)!);
        await File.WriteAllTextAsync(UnitPath, CreateUnit(Environment.ProcessPath!, Environment.GetEnvironmentVariable("PATH")!)).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, UserScope, "daemon-reload").ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, UserScope, "enable", UnitName).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, UserScope, "restart", UnitName).ConfigureAwait(false);
        var (exitCode, text) = await CommandLine.TryRunAsync("loginctl", "enable-linger").ConfigureAwait(false);
        await output.WriteLineAsync("The node is installed and running.").ConfigureAwait(false);
        if (exitCode != 0)
        {
            await output.WriteLineAsync($"It will stop when you sign out, because lingering could not be turned on: {text}").ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Stops and removes the service.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    internal static async Task<int> UninstallAsync(TextWriter output)
    {
        _ = await CommandLine.TryRunAsync(Tool, UserScope, "disable", "--now", UnitName).ConfigureAwait(false);
        File.Delete(UnitPath);
        await CommandLine.RunAsync(Tool, UserScope, "daemon-reload").ConfigureAwait(false);
        await output.WriteLineAsync("The node service is removed. Its settings are kept.").ConfigureAwait(false);
        return 0;
    }

    /// <summary>Checks whether the service starts with this computer.</summary>
    /// <returns>Whether it does.</returns>
    internal static async Task<bool> IsInstalledAsync() => (await CommandLine.TryRunAsync(Tool, UserScope, "is-enabled", UnitName).ConfigureAwait(false)).ExitCode == 0;

    /// <summary>Writes the unit.</summary>
    /// <param name="program">The node program.</param>
    /// <param name="searchPath">The search path to keep, because services get a shorter one that hides agents.</param>
    /// <returns>The unit.</returns>
    internal static string CreateUnit(string program, string searchPath) => $"""
        [Unit]
        Description=AgentGrid node
        After=network-online.target
        StartLimitIntervalSec=0

        [Service]
        ExecStart="{Escape(program)}" run {NodeRunner.Wait}
        Environment="PATH={Escape(searchPath)}"
        Restart=on-failure
        RestartSec=5
        TimeoutStopSec=20
        CPUWeight=50

        [Install]
        WantedBy=default.target

        """;

    /// <summary>Escapes text for a quoted unit value.</summary>
    /// <param name="value">The text.</param>
    /// <returns>The escaped text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Escape(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("%", "%%", StringComparison.Ordinal)
        .Replace("$", "$$", StringComparison.Ordinal);
}
