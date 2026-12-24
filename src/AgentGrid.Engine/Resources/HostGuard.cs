// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Resources;

/// <summary>Chooses how to keep the current operating system awake.</summary>
internal static class HostGuard
{
    /// <summary>What the operating system shows as the reason.</summary>
    internal const string Reason = "AgentGrid agents work on this computer";

    /// <summary>Creates the guard.</summary>
    /// <returns>The guard.</returns>
    internal static IHostGuard Create()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsHostGuard();
        }

        return new ToolHostGuard(OperatingSystem.IsMacOS() ? PlanMac : PlanLinux);
    }

    /// <summary>Finds what the host needs.</summary>
    /// <param name="mode">The owner's choice.</param>
    /// <param name="isBusy">Whether agents work or wait.</param>
    /// <returns>What it needs. An idle host can always be turned off.</returns>
    internal static HostNeeds Choose(AwakeMode mode, bool isBusy) => mode switch
    {
        AwakeMode.Never => HostNeeds.None,
        _ when isBusy => HostNeeds.Awake | HostNeeds.Running,
        AwakeMode.Always => HostNeeds.Awake,
        _ => HostNeeds.None,
    };

    /// <summary>Lists the commands that hold a lock of systemd, the strongest first. Some systems allow only the weaker ones.</summary>
    /// <param name="needs">What the host needs.</param>
    /// <returns>The commands. Each one ends together with this process.</returns>
    internal static string[][] PlanLinux(HostNeeds needs)
    {
        string[] locks = (needs & HostNeeds.Running) != 0 ? ["sleep:idle:shutdown", "sleep:idle", "idle"] : ["sleep:idle", "idle"];
        var watch = string.Create(CultureInfo.InvariantCulture, $"while kill -0 {Environment.ProcessId} 2>/dev/null; do sleep 5; done");
        return Array.ConvertAll<string, string[]>(
            locks,
            what => ["systemd-inhibit", $"--what={what}", "--who=AgentGrid", $"--why={Reason}", "--mode=block", "sh", "-c", watch]);
    }

    /// <summary>Lists the command that keeps a Mac awake. A Mac offers nothing to a background program that prevents turning it off.</summary>
    /// <param name="needs">What the host needs.</param>
    /// <returns>The command. It ends together with this process.</returns>
    internal static string[][] PlanMac(HostNeeds needs) =>
        (needs & HostNeeds.Awake) != 0 ? [["caffeinate", "-i", "-s", "-w", Environment.ProcessId.ToString(CultureInfo.InvariantCulture)]] : [];
}
