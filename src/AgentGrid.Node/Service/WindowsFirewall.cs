// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;

namespace AgentGrid.Node.Service;

/// <summary>Lets computers in private networks reach the node. The node itself only accepts them when its owner wants that.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsFirewall
{
    /// <summary>The part of the tool that changes the rules.</summary>
    private const string Context = "advfirewall firewall";

    /// <summary>Gets the firewall's tool.</summary>
    private static string Tool => Path.Combine(Environment.SystemDirectory, "netsh.exe");

    /// <summary>Lets a program accept connections. An older rule with the same name is replaced.</summary>
    /// <param name="name">The name of the rule.</param>
    /// <param name="program">The program.</param>
    /// <returns>A task that ends when the firewall knows.</returns>
    internal static async Task AllowAsync(string name, string program)
    {
        await RemoveAsync(name).ConfigureAwait(false);
        await CommandLine.RunAsync(Tool, [.. Context.Split(' '), "add", "rule", $"name={name}", "dir=in", "action=allow", $"program={program}", "profile=private,domain"]).ConfigureAwait(false);
    }

    /// <summary>Removes a rule. Nothing happens when there is none.</summary>
    /// <param name="name">The name of the rule.</param>
    /// <returns>A task that ends when the firewall knows.</returns>
    internal static async Task RemoveAsync(string name) =>
        _ = await CommandLine.TryRunAsync(Tool, [.. Context.Split(' '), "delete", "rule", $"name={name}"]).ConfigureAwait(false);
}
