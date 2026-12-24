// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using AgentGrid.Engine.Network;

namespace AgentGrid.Node.Service;

/// <summary>Lets other computers reach the node. The node itself only accepts them when its owner wants that.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsFirewall
{
    /// <summary>The name of the rules that people see in the list of Windows.</summary>
    private const string RuleName = "AgentGrid Node";

    /// <summary>The part of the tool that changes the rules.</summary>
    private const string Context = "advfirewall firewall";

    /// <summary>The calls a rule is about.</summary>
    private const string Incoming = "dir=in";

    /// <summary>The callers in a network that is not trusted: only computers next to this one. Tailscale has a rule of its own.</summary>
    private const string Neighbors = "remoteip=localsubnet";

    /// <summary>Gets the firewall's tool.</summary>
    private static string Tool => Path.Combine(Environment.SystemDirectory, "netsh.exe");

    /// <summary>Lets programs accept connections on a port. The older rules of AgentGrid are replaced.</summary>
    /// <param name="programs">The programs.</param>
    /// <param name="port">The port.</param>
    /// <param name="isPublic">Whether to include networks that Windows does not trust.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>A task that ends when the firewall knows.</returns>
    internal static async Task OpenAsync(List<string> programs, int port, bool isPublic, TextWriter output)
    {
        await LiftBlocksAsync(programs, port, output).ConfigureAwait(false);
        await CloseAsync(string.Empty).ConfigureAwait(false);
        foreach (var program in programs)
        {
            string[] rule = ["add", "rule", $"name={RuleName}", Incoming, "action=allow", $"program={program}", "protocol=TCP", $"localport={port}"];
            await CommandLine.RunAsync(Tool, [.. Context.Split(' '), .. rule, "profile=private,domain"]).ConfigureAwait(false);
            if (isPublic)
            {
                await CommandLine.RunAsync(Tool, [.. Context.Split(' '), .. rule, "profile=public", Neighbors]).ConfigureAwait(false);
            }
        }

        await output.WriteLineAsync($"Windows Firewall lets computers in {(isPublic ? "the same network" : "private networks")} reach AgentGrid on TCP port {port}.").ConfigureAwait(false);
    }

    /// <summary>Checks whether the owner has allowed networks that Windows does not trust.</summary>
    /// <param name="port">The port.</param>
    /// <returns>Whether that is so.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsPublic(int port) =>
        WindowsFirewallPolicy.ListRules(port).Exists(static rule => !rule.IsBlock && rule.Name == RuleName && (rule.Networks & FirewallNetworks.Public) != FirewallNetworks.None);

    /// <summary>Removes the rules of AgentGrid. Nothing happens when there are none.</summary>
    /// <param name="program">The program whose rules to remove, or an empty string for all of them.</param>
    /// <returns>A task that ends when the firewall knows.</returns>
    internal static async Task CloseAsync(string program)
    {
        string[] choice = program.Length > 0 ? [$"name={RuleName}", $"program={program}"] : [$"name={RuleName}"];
        _ = await CommandLine.TryRunAsync(Tool, [.. Context.Split(' '), "delete", "rule", .. choice]).ConfigureAwait(false);
    }

    /// <summary>Turns off the rules that keep callers away from AgentGrid. Windows makes them when somebody closes its own question, and they beat every other rule.</summary>
    /// <param name="programs">The programs.</param>
    /// <param name="port">The port.</param>
    /// <param name="output">Receives messages.</param>
    /// <returns>A task that ends when they are off. They stay in the list of Windows.</returns>
    private static async Task LiftBlocksAsync(List<string> programs, int port, TextWriter output)
    {
        foreach (var rule in WindowsFirewallPolicy.ListRules(port))
        {
            if (!rule.IsBlock || !programs.Exists(rule.IsFor))
            {
                continue;
            }

            var networks = rule.Networks == FirewallNetworks.None ? "any" : rule.Networks.ToString().Replace(" ", string.Empty, StringComparison.Ordinal);
            string[] change = ["set", "rule", $"name={rule.Name}", Incoming, $"program={rule.Program}", $"profile={networks}", "new", "enable=no"];
            await CommandLine.RunAsync(Tool, [.. Context.Split(' '), .. change]).ConfigureAwait(false);
            await output.WriteLineAsync($"Turned off the rule {rule.Name}, which blocked AgentGrid.").ConfigureAwait(false);
        }
    }
}
