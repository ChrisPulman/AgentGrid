// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;

namespace AgentGrid.Engine.Network;

/// <summary>Is a rule of Windows Firewall for calls from other computers.</summary>
internal sealed class FirewallRule
{
    /// <summary>The number of TCP among the protocols.</summary>
    private const string Tcp = "6";

    /// <summary>The start of the names of all fields with ports.</summary>
    private const string Ports = "LPort";

    /// <summary>The value of a field that is set.</summary>
    private const string Yes = "TRUE";

    /// <summary>Gets the name.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>Gets the program, or an empty string when the rule is for all of them.</summary>
    public string Program { get; private set; } = string.Empty;

    /// <summary>Gets the kinds of networks, or none when the rule is for all of them.</summary>
    public FirewallNetworks Networks { get; private set; }

    /// <summary>Gets a value indicating whether the rule blocks. A rule that blocks beats every other rule.</summary>
    public bool IsBlock { get; private set; }

    /// <summary>Gets or sets a value indicating whether the rule is in use, for incoming calls and for TCP.</summary>
    private bool IsUsed { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the rule has a condition that is not understood here.</summary>
    private bool IsSpecial { get; set; }

    /// <summary>Gets or sets a value indicating whether the rule only counts for some addresses of this computer.</summary>
    private bool IsForAddress { get; set; }

    /// <summary>Gets or sets a value indicating whether the rule names ports.</summary>
    private bool HasPorts { get; set; }

    /// <summary>Gets or sets a value indicating whether one of the ports is the wanted one.</summary>
    private bool HasPort { get; set; }

    /// <summary>Gets or sets a value indicating whether the rule names other computers.</summary>
    private bool HasCallers { get; set; }

    /// <summary>Gets or sets a value indicating whether the other computers include those of the same network.</summary>
    private bool HasNeighbors { get; set; }

    /// <summary>Reads a rule in the form in which Windows keeps it: fields with a name and a value between bars.</summary>
    /// <param name="text">The rule.</param>
    /// <param name="port">The port that matters.</param>
    /// <returns>The rule, or <see langword="null"/> when it says nothing about calls to that port.</returns>
    internal static FirewallRule? Read(string text, int port)
    {
        var rule = new FirewallRule();
        var fields = text.AsSpan();
        foreach (var part in fields.Split('|'))
        {
            var field = fields[part];
            var split = field.IndexOf('=');
            if (split > 0)
            {
                rule.Add(field[..split], field[(split + 1)..], port);
            }
        }

        return rule.IsUsed && (rule.HasPort || !rule.HasPorts) ? rule : null;
    }

    /// <summary>Checks whether the rule lets other computers of the same network call a program.</summary>
    /// <param name="program">The program.</param>
    /// <param name="network">The kind of network.</param>
    /// <param name="isPrivate">Whether only the network of Tailscale matters, for which Tailscale has rules with its own address.</param>
    /// <returns>Whether it does.</returns>
    internal bool Allows(string program, FirewallNetworks network, bool isPrivate) =>
        !IsBlock && !IsSpecial && (isPrivate || !IsForAddress) && (HasNeighbors || !HasCallers) && Covers(network) && (Program.Length == 0 || IsFor(program));

    /// <summary>Checks whether the rule keeps other computers away from a program.</summary>
    /// <param name="program">The program.</param>
    /// <param name="network">The kind of network.</param>
    /// <returns>Whether it does.</returns>
    internal bool Blocks(string program, FirewallNetworks network) => BlocksEverything(network) || (IsBlock && Covers(network) && IsFor(program));

    /// <summary>Checks whether the rule keeps other computers away from every program.</summary>
    /// <param name="networks">The kinds of networks. One of them is enough.</param>
    /// <returns>Whether it does.</returns>
    internal bool BlocksEverything(FirewallNetworks networks) =>
        IsBlock && Program.Length == 0 && !IsSpecial && !IsForAddress && !HasCallers && (Networks == FirewallNetworks.None || (Networks & networks) != FirewallNetworks.None);

    /// <summary>Checks whether the rule names a program.</summary>
    /// <param name="program">The program.</param>
    /// <returns>Whether it does.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal bool IsFor(string program) => string.Equals(Program, program, StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks whether a field names a port.</summary>
    /// <param name="text">A port or a range of them.</param>
    /// <param name="port">The port.</param>
    /// <returns>Whether it does.</returns>
    private static bool Contains(ReadOnlySpan<char> text, int port)
    {
        var dash = text.IndexOf('-');
        return int.TryParse(dash < 0 ? text : text[..dash], CultureInfo.InvariantCulture, out var first)
            && int.TryParse(text[(dash + 1)..], CultureInfo.InvariantCulture, out var last)
            && first <= port
            && port <= last;
    }

    /// <summary>Checks whether the rule counts in a kind of network.</summary>
    /// <param name="network">The kind of network.</param>
    /// <returns>Whether it does.</returns>
    private bool Covers(FirewallNetworks network) => Networks == FirewallNetworks.None || (Networks & network) == network;

    /// <summary>Adds a field.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="value">Its value.</param>
    /// <param name="port">The port that matters.</param>
    private void Add(ReadOnlySpan<char> name, ReadOnlySpan<char> value, int port)
    {
        if (name.StartsWith(Ports))
        {
            HasPorts = true;
            HasPort |= Contains(value, port);
            return;
        }

        switch (name)
        {
            case "Action":
                {
                    IsBlock = value.SequenceEqual("Block");
                    break;
                }

            case "Active":
                {
                    IsUsed &= value.Equals(Yes, StringComparison.OrdinalIgnoreCase);
                    break;
                }

            case "Dir":
                {
                    IsUsed &= value.SequenceEqual("In");
                    break;
                }

            case "Protocol":
                {
                    IsUsed &= value.SequenceEqual(Tcp);
                    break;
                }

            default:
                {
                    AddCondition(name, value);
                    break;
                }
        }
    }

    /// <summary>Adds a field that says when the rule counts.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="value">Its value.</param>
    private void AddCondition(ReadOnlySpan<char> name, ReadOnlySpan<char> value)
    {
        switch (name)
        {
            case "Name":
                {
                    Name = value.ToString();
                    break;
                }

            case "App":
                {
                    Program = Environment.ExpandEnvironmentVariables(value.ToString());
                    break;
                }

            case "Profile":
                {
                    Networks |= Enum.TryParse<FirewallNetworks>(value, out var network) ? network : FirewallNetworks.None;
                    break;
                }

            case "RA4" or "RA6" or "RA42" or "RA62":
                {
                    HasCallers = true;
                    HasNeighbors |= value.SequenceEqual("LocalSubnet");
                    break;
                }

            case "LA4" or "LA6":
                {
                    IsForAddress = true;
                    break;
                }

            case "Desc" or "EmbedCtxt" or "Edge" or "Defer":
                {
                    break;
                }

            default:
                {
                    IsSpecial = true;
                    break;
                }
        }
    }
}
