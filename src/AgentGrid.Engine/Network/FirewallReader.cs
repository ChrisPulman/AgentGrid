// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Projects;
using Microsoft.Win32;

namespace AgentGrid.Engine.Network;

/// <summary>Finds out whether the firewall of this computer lets others call the node. It changes nothing.</summary>
internal static class FirewallReader
{
    /// <summary>The key of the node's service in Windows.</summary>
    private const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\AgentGridNode";

    /// <summary>The tool of the firewall on a Mac.</summary>
    private const string MacTool = "/usr/libexec/ApplicationFirewall/socketfilterfw";

    /// <summary>What to do on a Mac.</summary>
    private const string MacAdvice = "If others cannot connect: the firewall of this Mac is on. Allow AgentGrid and agentgrid-node in System Settings, Network, Firewall, Options.";

    /// <summary>The number with which the tool of firewalld ends when the answer is no.</summary>
    private const int No = 1;

    /// <summary>What to do when AgentGrid may not look.</summary>
    private const string AdministratorAdvice = "Only an administrator can see whether the firewall lets others in. To make sure, open a terminal and run:";

    /// <summary>What it means when every call is blocked, but only in a public network.</summary>
    private const string PartlyShutAdvice =
        "Computers in your private network can connect. Windows Firewall blocks all incoming connections in another network of this computer, which Windows treats as public.";

    /// <summary>What to do when Windows ignores all rules.</summary>
    private const string ShutAdvice = "Windows Firewall blocks all incoming connections. Turn that off in Windows Security, Firewall & network protection, the active network.";

    /// <summary>The tool of the firewall on Fedora and its relatives.</summary>
    private const string FedoraTool = "firewall-cmd";

    /// <summary>The settings of the firewall on Ubuntu and its relatives. Only an administrator can read its rules.</summary>
    private const string UbuntuSettings = "/etc/ufw/ufw.conf";

    /// <summary>How long a tool may take.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(5);

    /// <summary>Asks the firewall.</summary>
    /// <param name="program">The program that runs the node when it is not the service.</param>
    /// <param name="isRunning">Whether that program runs the node now, although there may be a service.</param>
    /// <param name="port">The port of the node.</param>
    /// <param name="isPrivate">Whether the node only accepts the network of Tailscale.</param>
    /// <returns>The status.</returns>
    internal static Task<FirewallStatus> ReadAsync(string program, bool isRunning, int port, bool isPrivate)
    {
        if (OperatingSystem.IsWindows())
        {
            return Task.Run(() => OperatingSystem.IsWindows() ? ReadWindows(program, isRunning, port, isPrivate) : FirewallStatus.Open);
        }

        if (OperatingSystem.IsMacOS())
        {
            return ReadMacAsync();
        }

        // Tailscale lets its own network through on Linux.
        return isPrivate ? Task.FromResult(FirewallStatus.Open) : ReadLinuxAsync(port);
    }

    /// <summary>Finds the program of the node's service.</summary>
    /// <returns>The program, or an empty string when the service is not installed.</returns>
    [SupportedOSPlatform("windows")]
    internal static string FindService()
    {
        using var key = Registry.LocalMachine.OpenSubKey(ServiceKey);
        return key?.GetValue("ImagePath") is string command && command.Split('"') is [_, var program, ..] ? program : string.Empty;
    }

    /// <summary>Creates the command that lets the local network through ufw.</summary>
    /// <param name="network">The local network, or an empty string.</param>
    /// <param name="port">The port.</param>
    /// <returns>The command.</returns>
    internal static string CreateUbuntuCommand(string network, int port) =>
        network.Length > 0 ? $"sudo ufw allow from {network} to any port {port} proto tcp" : $"sudo ufw allow {port}/tcp";

    /// <summary>Creates the command that lets the local network through firewalld.</summary>
    /// <param name="network">The local network, or an empty string.</param>
    /// <param name="port">The port.</param>
    /// <returns>The command.</returns>
    internal static string CreateFedoraCommand(string network, int port)
    {
        var rule = network.Length > 0 ? $"--add-rich-rule='{CreateRule(network, port)}'" : $"--add-port={port}/tcp";
        return $"sudo {FedoraTool} --permanent {rule} && sudo {FedoraTool} --reload";
    }

    /// <summary>Creates the rule of firewalld that lets a network reach the node.</summary>
    /// <param name="network">The network.</param>
    /// <param name="port">The port.</param>
    /// <returns>The rule.</returns>
    private static string CreateRule(string network, int port) => $"""rule family="ipv4" source address="{network}" port port="{port}" protocol="tcp" accept""";

    /// <summary>Asks Windows Firewall.</summary>
    /// <param name="program">The program that runs the node when it is not the service.</param>
    /// <param name="isRunning">Whether that program runs the node now.</param>
    /// <param name="port">The port of the node.</param>
    /// <param name="isPrivate">Whether the node only accepts the network of Tailscale.</param>
    /// <returns>The status.</returns>
    [SupportedOSPlatform("windows")]
    private static FirewallStatus ReadWindows(string program, bool isRunning, int port, bool isPrivate)
    {
        if (WindowsFirewallPolicy.Read() is not { } mode)
        {
            return FirewallStatus.Unknown;
        }

        var relevant = FirewallRules.FindRelevant(mode.Current, isPrivate);
        var shut = relevant & mode.Shut;
        if (shut != FirewallNetworks.None && (shut != FirewallNetworks.Public || relevant == FirewallNetworks.Public))
        {
            return FirewallStatus.Ask(ShutAdvice);
        }

        var guarded = relevant & mode.Guarded & ~shut;

        var rules = WindowsFirewallPolicy.ListRules(port, mode.IsManaged);
        var service = FindService();
        var closed = FirewallNetworks.None;
        if (service.Length == 0 || isRunning)
        {
            closed |= FirewallRules.FindClosed(rules, program, guarded, isPrivate);
        }

        // The service takes over as soon as the program ends.
        if (service.Length > 0)
        {
            closed |= FirewallRules.FindClosed(rules, service, guarded, isPrivate);
        }

        if (closed != FirewallNetworks.None)
        {
            return DescribeClosed(mode, rules, relevant, closed, port);
        }

        return shut == FirewallNetworks.None ? FirewallStatus.Open : FirewallStatus.Ask(PartlyShutAdvice);
    }

    /// <summary>Says what can be done about a closed firewall.</summary>
    /// <param name="mode">How it is set up.</param>
    /// <param name="rules">Its rules.</param>
    /// <param name="relevant">The networks that matter.</param>
    /// <param name="closed">Those in which it is closed.</param>
    /// <param name="port">The port of the node.</param>
    /// <returns>The status.</returns>
    [SupportedOSPlatform("windows")]
    private static FirewallStatus DescribeClosed(FirewallMode mode, List<FirewallRule> rules, FirewallNetworks relevant, FirewallNetworks closed, int port)
    {
        if (mode.IsManaged)
        {
            return FirewallStatus.Ask($"Windows Firewall blocks other computers, and your organization manages it. Ask your administrator to allow TCP port {port} for AgentGrid.");
        }

        // Somebody made such a rule on purpose, so AgentGrid does not touch it.
        return rules.Find(rule => rule.BlocksEverything(closed)) is { } block
            ? FirewallStatus.Ask($"The rule {block.Name} of Windows Firewall blocks TCP port {port} for every program. Turn it off there if other computers are to connect.")
            : FirewallStatus.Closed(port, (closed & FirewallNetworks.Public) != FirewallNetworks.None, closed != relevant);
    }

    /// <summary>Asks the firewall of a Mac.</summary>
    /// <returns>The status.</returns>
    private static async Task<FirewallStatus> ReadMacAsync()
    {
        var answer = await RunAsync(MacTool, "--getglobalstate").ConfigureAwait(false);
        if (answer is not { IsSuccess: true })
        {
            return FirewallStatus.Unknown;
        }

        return answer.Output.Contains("enabled", StringComparison.OrdinalIgnoreCase) ? FirewallStatus.Ask(MacAdvice) : FirewallStatus.Open;
    }

    /// <summary>Asks the firewalls of Linux.</summary>
    /// <param name="port">The port of the node.</param>
    /// <returns>The status.</returns>
    private static async Task<FirewallStatus> ReadLinuxAsync(int port)
    {
        var network = HostAddresses.FindNetwork();
        if (IsUbuntuOn())
        {
            return FirewallStatus.Ask($"{AdministratorAdvice} {CreateUbuntuCommand(network, port)}");
        }

        if (await RunAsync(FedoraTool, "--state").ConfigureAwait(false) is not { IsSuccess: true })
        {
            return FirewallStatus.Unknown;
        }

        // The command below adds a rule for the network, which the first question does not find.
        var byPort = await RunAsync(FedoraTool, $"--query-port={port}/tcp").ConfigureAwait(false);
        var byNetwork = byPort is { IsSuccess: true } || network.Length == 0
            ? byPort
            : await RunAsync(FedoraTool, $"--query-rich-rule={CreateRule(network, port)}").ConfigureAwait(false);
        if (byNetwork is { IsSuccess: true })
        {
            return FirewallStatus.Open;
        }

        // On servers only an administrator may ask, and the tool then ends with another number.
        var problem = byPort?.Code == No && byNetwork?.Code == No
            ? "The firewall of this computer blocks others. To let your local network in, open a terminal and run:"
            : AdministratorAdvice;
        return FirewallStatus.Ask($"{problem} {CreateFedoraCommand(network, port)}");
    }

    /// <summary>Checks whether ufw is on.</summary>
    /// <returns>Whether it is.</returns>
    private static bool IsUbuntuOn()
    {
        try
        {
            return File.Exists(UbuntuSettings) && File.ReadAllText(UbuntuSettings).Contains("ENABLED=yes", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(exception.Message);
            return false;
        }
    }

    /// <summary>Runs a tool that only reads.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="argument">What to read.</param>
    /// <returns>The answer, or <see langword="null"/> when the tool is not there or takes too long.</returns>
    private static async Task<GitResult?> RunAsync(string tool, string argument)
    {
        using var deadline = new CancellationTokenSource(_patience);
        try
        {
            return await ToolProcess.RunAsync(new(tool, [argument]) { RedirectStandardOutput = true, RedirectStandardError = true }, deadline.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is Win32Exception or OperationCanceledException)
        {
            Debug.WriteLine(exception.Message);
            return null;
        }
    }
}
