// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Node;

/// <summary>Sets up the private network that connects this computer with others, wherever they are.</summary>
/// <param name="tailnet">The network.</param>
/// <param name="output">Receives messages.</param>
internal sealed class NetworkCommand(ITailnet tailnet, TextWriter output)
{
    /// <summary>The installation on Linux, as its maker describes it. It asks for the password of an administrator itself.</summary>
    private const string LinuxInstall = "curl -fsSL https://tailscale.com/install.sh | sh";

    /// <summary>Runs a program that talks to the person at the terminal.</summary>
    /// <param name="program">The program.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <returns>Whether it succeeded.</returns>
    internal static async Task<bool> RunInTerminalAsync(string program, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(program, arguments));
        return process is not null && (await process.WaitForExitStatusAsync(CancellationToken.None).ConfigureAwait(false)).ExitCode == 0;
    }

    /// <summary>Sets the network up and lets the node use it.</summary>
    /// <returns>Zero on success.</returns>
    internal async Task<int> RunAsync()
    {
        if (!await ConnectAsync().ConfigureAwait(false))
        {
            return 1;
        }

        var store = new NodeStore(AgentGridPaths.Node);
        var settings = store.LoadSettings();
        if (settings.Address == NodeSettings.LoopbackAddress)
        {
            // Nobody could connect before, so only the private network gets access now.
            store.SaveSettings(settings with { Address = NodeSettings.AnyAddress, IsPrivate = true });
        }

        await output.WriteLineAsync("Your other computers can connect over Tailscale. Run agentgrid-node pair to get a code for a master.").ConfigureAwait(false);
        await FirewallCommand.ShowAsync(FirewallCommand.LoadSettings(), output).ConfigureAwait(false);
        return 0;
    }

    /// <summary>Installs and connects Tailscale where that is needed.</summary>
    /// <returns>Whether this computer is connected.</returns>
    /// <exception cref="IOException">A step did not work.</exception>
    internal async Task<bool> ConnectAsync()
    {
        var status = await tailnet.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        if (status.State == TailnetState.Missing)
        {
            await output.WriteLineAsync("Installing Tailscale. It connects your computers with each other, encrypted and without open ports.").ConfigureAwait(false);
            if (!await InstallAsync().ConfigureAwait(false))
            {
                return false;
            }

            status = await tailnet.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        }

        if (status.State is TailnetState.Disconnected)
        {
            await SignInAsync().ConfigureAwait(false);
            status = await tailnet.ReadAsync(CancellationToken.None).ConfigureAwait(false);
        }

        await output.WriteLineAsync(status.Describe()).ConfigureAwait(false);
        return status.State == TailnetState.Connected;
    }

    /// <summary>Installs Tailscale.</summary>
    /// <returns>Whether it is installed.</returns>
    private async Task<bool> InstallAsync()
    {
        if (tailnet.CanInstall)
        {
            await tailnet.InstallAsync(CancellationToken.None).ConfigureAwait(false);
            return true;
        }

        if (OperatingSystem.IsLinux())
        {
            return await RunInTerminalAsync("sh", "-c", LinuxInstall).ConfigureAwait(false);
        }

        await output.WriteLineAsync($"Install Tailscale from {Tailscale.Page}, sign in to it, and run this command again.").ConfigureAwait(false);
        return false;
    }

    /// <summary>Signs this computer in. The person does that on a web page.</summary>
    /// <returns>A task that ends when the computer is connected.</returns>
    private async Task SignInAsync()
    {
        await output.WriteLineAsync("Open the link that appears and sign in. Use the same Tailscale account on all your computers.").ConfigureAwait(false);
        if (!tailnet.CanConnect)
        {
            _ = await RunInTerminalAsync("sudo", "tailscale", "up").ConfigureAwait(false);
            return;
        }

        await tailnet.ConnectAsync(output.WriteLine, CancellationToken.None).ConfigureAwait(false);
    }
}
