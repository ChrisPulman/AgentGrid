// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace AgentGrid.Engine.Network;

/// <summary>Reads what Windows Firewall does now. Everybody may read it, only administrators can change it.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class WindowsFirewallPolicy
{
    /// <summary>The key with the rules of this computer.</summary>
    private const string OwnRules = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";

    /// <summary>The key with the rules of a company.</summary>
    private const string CompanyRules = @"SOFTWARE\Policies\Microsoft\WindowsFirewall\FirewallRules";

    /// <summary>The place of the method that lets go of the object.</summary>
    private const int ReleaseMethod = 2;

    /// <summary>The place of the method that names the current kinds of networks.</summary>
    private const int NetworksMethod = 7;

    /// <summary>The place of the method that says whether the firewall is on.</summary>
    private const int EnabledMethod = 8;

    /// <summary>The place of the method that says whether every call is blocked.</summary>
    private const int ShutMethod = 12;

    /// <summary>The place of the method that says whether the rules of this computer count.</summary>
    private const int ManagedMethod = 28;

    /// <summary>The answer when a company decides.</summary>
    private const int Managed = 1;

    /// <summary>Asks the firewall how it is set up now.</summary>
    /// <returns>The answer, or <see langword="null"/> when the firewall cannot be asked.</returns>
    internal static FirewallMode? Read()
    {
        if (NativeMethods.CoCreateInstance(NativeMethods.FirewallPolicy, 0, NativeMethods.InProcess, NativeMethods.FirewallPolicyInterface, out var policy) < 0)
        {
            return null;
        }

        var methods = *(void***)policy;
        try
        {
            int current;
            if (((delegate* unmanaged<void*, int*, int>)methods[NetworksMethod])(policy, &current) < 0)
            {
                return null;
            }

            var present = FirewallNetworks.None;
            var guarded = FirewallNetworks.None;
            var shut = FirewallNetworks.None;
            foreach (var network in FirewallRules.All)
            {
                if ((current & (int)network) == 0)
                {
                    continue;
                }

                present |= network;
                if (!Ask(policy, EnabledMethod, network))
                {
                    continue;
                }

                guarded |= network;
                shut |= Ask(policy, ShutMethod, network) ? network : FirewallNetworks.None;
            }

            int state;
            var isManaged = ((delegate* unmanaged<void*, int*, int>)methods[ManagedMethod])(policy, &state) >= 0 && state == Managed;
            return new(present, guarded, shut, isManaged);
        }
        finally
        {
            _ = ((delegate* unmanaged<void*, uint>)methods[ReleaseMethod])(policy);
        }
    }

    /// <summary>Lists the rules about calls to a port.</summary>
    /// <param name="port">The port.</param>
    /// <param name="isManaged">Whether only the rules of a company count.</param>
    /// <returns>The rules.</returns>
    internal static List<FirewallRule> ListRules(int port, bool isManaged = false)
    {
        List<FirewallRule> rules = [];
        if (!isManaged)
        {
            AddRules(rules, OwnRules, port);
        }

        AddRules(rules, CompanyRules, port);
        return rules;
    }

    /// <summary>Asks the firewall a question about a kind of network.</summary>
    /// <param name="policy">The object of the firewall.</param>
    /// <param name="method">The place of the method that answers it.</param>
    /// <param name="network">The kind of network.</param>
    /// <returns>Whether the answer is yes.</returns>
    private static bool Ask(void* policy, int method, FirewallNetworks network)
    {
        short answer;
        return ((delegate* unmanaged<void*, int, short*, int>)(*(void***)policy)[method])(policy, (int)network, &answer) >= 0 && answer != 0;
    }

    /// <summary>Adds the rules of a key.</summary>
    /// <param name="rules">The rules.</param>
    /// <param name="path">The key.</param>
    /// <param name="port">The port.</param>
    private static void AddRules(List<FirewallRule> rules, string path, int port)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        foreach (var name in key?.GetValueNames() ?? [])
        {
            if (key!.GetValue(name) is string text && FirewallRule.Read(text, port) is { } rule)
            {
                rules.Add(rule);
            }
        }
    }

    /// <summary>Declares the calls that create the object of the firewall.</summary>
    private static partial class NativeMethods
    {
        /// <summary>Asks for an object inside this process.</summary>
        internal const uint InProcess = 1;

        /// <summary>The settings of the firewall.</summary>
        internal static readonly Guid FirewallPolicy = new("E2B3C97F-6AE1-41AC-817A-F6F92166D7DD");

        /// <summary>The methods of the settings.</summary>
        internal static readonly Guid FirewallPolicyInterface = new("98325047-C671-4174-8D81-DEFCD3F03186");

        /// <summary>Creates an object.</summary>
        /// <param name="kind">Its kind.</param>
        /// <param name="outer">Always zero.</param>
        /// <param name="context">Where it runs.</param>
        /// <param name="methods">Its methods.</param>
        /// <param name="instance">The object.</param>
        /// <returns>A negative number when it does not work.</returns>
        [LibraryImport("ole32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial int CoCreateInstance(in Guid kind, nint outer, uint context, in Guid methods, out void* instance);
    }
}
