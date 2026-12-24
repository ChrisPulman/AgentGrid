// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using AgentGrid.Core;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;
using AgentGrid.Node.Service;

namespace AgentGrid.Node;

/// <summary>Shows whether the firewall blocks other computers, and opens it when the owner wants that.</summary>
internal static class FirewallCommand
{
    /// <summary>The option that allows networks the operating system does not trust.</summary>
    private const string PublicOption = "public";

    /// <summary>The command that opens the firewall.</summary>
    private const string OpenOption = "open";

    /// <summary>What has to be done in a terminal.</summary>
    private const string OpenHint = "To allow that, run: agentgrid-node firewall open";

    /// <summary>Runs the command.</summary>
    /// <param name="options">What to do.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    /// <exception cref="InvalidOperationException">The options are wrong.</exception>
    internal static async Task<int> RunAsync(ReadOnlyMemory<string> options, TextWriter output)
    {
        if (options.IsEmpty)
        {
            await ShowAsync(LoadSettings(), output).ConfigureAwait(false);
            return 0;
        }

        switch (options.Span[0])
        {
            case OpenOption:
                {
                    var port = FindPort(options.Span);
                    var isPublic = options.Span.Contains(PublicOption);
                    var settings = LoadSettings();
                    return await OpenAsync(settings, port ?? settings.Port, isPublic, output).ConfigureAwait(false);
                }

            case "close":
                {
                    return await CloseAsync(output).ConfigureAwait(false);
                }

            default:
                {
                    throw new InvalidOperationException("Use agentgrid-node firewall, agentgrid-node firewall open [public] or agentgrid-node firewall close.");
                }
        }
    }

    /// <summary>Reads the settings of the node.</summary>
    /// <returns>The settings.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static NodeSettings LoadSettings() => new NodeStore(AgentGridPaths.Node).LoadSettings();

    /// <summary>Asks the firewall what it does with the node.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The answer.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static Task<FirewallStatus> ReadAsync(NodeSettings settings) =>
        FirewallReader.ReadAsync(FindRunner(), isRunning: false, settings.Port, settings.IsPrivate);

    /// <summary>Says what the firewall does, when that matters.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>A task that ends when it is said.</returns>
    internal static async Task ShowAsync(NodeSettings settings, TextWriter output)
    {
        if (!settings.IsShared)
        {
            await output.WriteLineAsync("Only this computer can connect, so the firewall does not matter.").ConfigureAwait(false);
            return;
        }

        var status = await ReadAsync(settings).ConfigureAwait(false);
        await output.WriteLineAsync(status.State switch
        {
            FirewallState.Unknown => $"AgentGrid found no firewall that it can ask. Another one can still block TCP port {settings.Port}.",
            FirewallState.Open => $"The firewall lets other computers reach TCP port {settings.Port}.",
            FirewallState.Closed => $"{status.Advice}\n{OpenHint}{(status.IsPublic ? $" {PublicOption}" : string.Empty)}",
            _ => status.Advice,
        }).ConfigureAwait(false);
    }

    /// <summary>Opens the firewall, or says how a person does it where AgentGrid has no way.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="port">The port.</param>
    /// <param name="isPublic">Whether computers of a network that is not trusted may connect as well.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero when it is open.</returns>
    internal static async Task<int> OpenAsync(NodeSettings settings, int port, bool isPublic, TextWriter output)
    {
        if (!OperatingSystem.IsWindows())
        {
            var advice = await ReadAsync(settings with { Port = port }).ConfigureAwait(false);
            await ShowAsync(settings with { Port = port }, output).ConfigureAwait(false);
            return advice.Advice.Length == 0 ? 0 : 1;
        }

        if (Environment.IsPrivilegedProcess)
        {
            await WindowsFirewall.OpenAsync(FindPrograms(), port, isPublic, output).ConfigureAwait(false);
            return 0;
        }

        await output.WriteLineAsync($"Windows asks for the rights of an administrator now, to open TCP port {port} for AgentGrid.").ConfigureAwait(false);
        var result = await Elevation.RunAsync($"firewall {OpenOption} {port}{(isPublic ? $" {PublicOption}" : string.Empty)}", output).ConfigureAwait(false);
        await ShowAsync(settings, output).ConfigureAwait(false);
        return result;
    }

    /// <summary>Takes back what AgentGrid has opened.</summary>
    /// <param name="output">Receives messages.</param>
    /// <returns>Zero on success.</returns>
    private static async Task<int> CloseAsync(TextWriter output)
    {
        if (!OperatingSystem.IsWindows())
        {
            await output.WriteLineAsync("AgentGrid has not changed the firewall of this computer.").ConfigureAwait(false);
            return 0;
        }

        var result = 0;
        if (Environment.IsPrivilegedProcess)
        {
            await WindowsFirewall.CloseAsync(string.Empty).ConfigureAwait(false);
        }
        else
        {
            result = await Elevation.RunAsync("firewall close", output).ConfigureAwait(false);
        }

        if (result == 0)
        {
            await output.WriteLineAsync("The rules of AgentGrid are removed from Windows Firewall.").ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Finds the program that runs the node when there is no service: the application when it is open, or this one.</summary>
    /// <returns>The program.</returns>
    private static string FindRunner()
    {
        var application = Path.Combine(AppContext.BaseDirectory, "AgentGrid.exe");
        if (!OperatingSystem.IsWindows() || !File.Exists(application))
        {
            return Environment.ProcessPath!;
        }

        var running = Process.GetProcessesByName("AgentGrid");
        foreach (var process in running)
        {
            process.Dispose();
        }

        return running.Length > 0 ? application : Environment.ProcessPath!;
    }

    /// <summary>Lists the programs that can run the node: the application next to this one, this one, and the one of the service.</summary>
    /// <returns>The programs.</returns>
    [SupportedOSPlatform("windows")]
    private static List<string> FindPrograms()
    {
        List<string> programs = [Environment.ProcessPath!];
        string[] others = [Path.Combine(AppContext.BaseDirectory, "AgentGrid.exe"), FirewallReader.FindService()];
        foreach (var program in others)
        {
            if (File.Exists(program) && !programs.Exists(item => string.Equals(item, program, StringComparison.OrdinalIgnoreCase)))
            {
                programs.Add(program);
            }
        }

        return programs;
    }

    /// <summary>Finds a port among the options.</summary>
    /// <param name="options">The options.</param>
    /// <returns>The port, or <see langword="null"/> when none is named.</returns>
    /// <exception cref="InvalidOperationException">An option is neither a port nor a word that is known.</exception>
    private static int? FindPort(ReadOnlySpan<string> options)
    {
        int? port = null;
        foreach (var option in options[1..])
        {
            if (option == PublicOption)
            {
                continue;
            }

            port = int.TryParse(option, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is > 0 and <= IPEndPoint.MaxPort
                ? number
                : throw new InvalidOperationException($"{option} is not a port.");
        }

        return port;
    }
}
