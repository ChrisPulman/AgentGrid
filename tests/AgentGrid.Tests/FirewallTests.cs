// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how AgentGrid finds out that a firewall is in the way. No test changes a firewall.</summary>
internal sealed class FirewallTests
{
    /// <summary>The program that other computers call.</summary>
    private const string Program = @"C:\Apps\AgentGrid.exe";

    /// <summary>The start of a rule that allows calls.</summary>
    private const string Allow = "v2.33|Action=Allow|Active=TRUE|Dir=In|Protocol=6|";

    /// <summary>The start of a rule that blocks calls.</summary>
    private const string Block = "v2.33|Action=Block|Active=TRUE|Dir=In|Protocol=6|";

    /// <summary>The end of a rule for the program.</summary>
    private const string ForProgram = $"App={Program}|Name=AgentGrid Node|";

    /// <summary>The port of the node.</summary>
    private const int Port = 47_821;

    /// <summary>A rule only helps when it is for the program, the port and the kind of network.</summary>
    /// <param name="rule">The rule.</param>
    /// <param name="isOpen">Whether other computers get through in a private network.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments($"{Allow}Profile=Private|LPort=47821|{ForProgram}", true)]
    [Arguments($"{Allow}LPort2_10=47000-48000|{ForProgram}", true)]
    [Arguments($@"{Allow}App=c:\apps\agentgrid.exe|Name=Lower case|Desc=Any|Defer=User|", true)]
    [Arguments($"{Allow}Profile=Private|Profile=Domain|RA4=LocalSubnet|RA6=LocalSubnet|LPort=47821|Name=Every program|", true)]
    [Arguments($"v2.33|Action=Allow|Active=TRUE|Dir=In|{ForProgram}", true)]
    [Arguments($"{Allow}Profile=Public|LPort=47821|{ForProgram}", false)]
    [Arguments($"{Allow}Profile=Private|LPort=47822|{ForProgram}", false)]
    [Arguments($@"{Allow}Profile=Private|App=C:\Other.exe|Name=Other|", false)]
    [Arguments($"{Allow}RA4=192.0.2.7|{ForProgram}", false)]
    [Arguments($"{Allow}LA4=100.101.102.103|{ForProgram}", false)]
    [Arguments($"{Allow}PFN=Some.App_1|Name=An app of the store|", false)]
    [Arguments($"{Allow}Svc=dnscache|{ForProgram}", false)]
    [Arguments($"v2.33|Action=Allow|Active=FALSE|Dir=In|Protocol=6|{ForProgram}", false)]
    [Arguments($"v2.33|Action=Allow|Active=TRUE|Dir=Out|Protocol=6|{ForProgram}", false)]
    [Arguments($"v2.33|Action=Allow|Active=TRUE|Dir=In|Protocol=17|{ForProgram}", false)]
    internal async Task RulesAreUnderstood(string rule, bool isOpen) =>
        await Assert.That(IsOpen(FirewallNetworks.Private, isPrivate: false, rule)).IsEqualTo(isOpen);

    /// <summary>A rule that blocks beats the others, every current network counts, and the rule of Tailscale only helps the network of Tailscale.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RulesWorkTogether()
    {
        const string Private = $"{Allow}Profile=Private|{ForProgram}";
        await Assert.That(IsOpen(FirewallNetworks.Private, isPrivate: false, Private, $"{Block}{ForProgram}")).IsFalse();
        await Assert.That(IsOpen(FirewallNetworks.Private, isPrivate: false, Private, $"{Block}LPort=47821|Name=Every program|")).IsFalse();
        await Assert.That(IsOpen(FirewallNetworks.Private, isPrivate: false, Private, $"{Block}Profile=Public|{ForProgram}")).IsTrue();
        await Assert.That(IsOpen(FirewallNetworks.Private | FirewallNetworks.Public, isPrivate: false, Private)).IsFalse();
        await Assert.That(IsOpen(FirewallNetworks.None, isPrivate: false)).IsTrue();

        // Tailscale tells Windows that its network is private, also while the Wi-Fi next to it is public.
        const string Tailscale = $"{Allow}Profile=Domain|Profile=Private|LA4=100.101.102.103|Name=Tailscale-In|";
        await Assert.That(IsOpen(FirewallNetworks.Private | FirewallNetworks.Public, isPrivate: true, Tailscale)).IsTrue();
        await Assert.That(IsOpen(FirewallNetworks.Private | FirewallNetworks.Public, isPrivate: false, Tailscale)).IsFalse();
    }

    /// <summary>On Linux the user gets a command that only lets the local network in.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CommandsNameTheLocalNetwork()
    {
        const string Network = "192.0.2.0/24";
        await Assert.That(FirewallReader.CreateUbuntuCommand(Network, Port)).IsEqualTo("sudo ufw allow from 192.0.2.0/24 to any port 47821 proto tcp");
        await Assert.That(FirewallReader.CreateUbuntuCommand(string.Empty, Port)).IsEqualTo("sudo ufw allow 47821/tcp");
        await Assert.That(FirewallReader.CreateFedoraCommand(Network, Port)).Contains("source address=\"192.0.2.0/24\" port port=\"47821\"").And.EndsWith("--reload");
        await Assert.That(Advice.Read($"Open a terminal and run: {FirewallReader.CreateFedoraCommand(Network, Port)}").Command).StartsWith("sudo firewall-cmd").And.EndsWith("--reload");
    }

    /// <summary>The user is not told that nobody can connect when only one of two networks is closed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClosedNetworkIsNamed()
    {
        await Assert.That(FirewallStatus.Closed(Port, isPublic: true).Advice).StartsWith("Windows Firewall blocks other computers");
        await Assert.That(FirewallStatus.Closed(Port, isPublic: true, isPartly: true).Advice).StartsWith("Computers in your private network can connect.");
        await Assert.That(FirewallStatus.Ask("Look.").CanOpen).IsFalse();
    }

    /// <summary>The firewall of this computer can be read without the rights of an administrator.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FirewallIsRead()
    {
        var status = await FirewallReader.ReadAsync(Environment.ProcessPath!, isRunning: true, Port, isPrivate: false);
        await Assert.That(status.State is FirewallState.Open or FirewallState.Unknown).IsEqualTo(status.Advice.Length == 0);
        await Assert.That(OperatingSystem.IsWindows() && status.State == FirewallState.Unknown).IsFalse();
        await Assert.That(status.CanOpen && !OperatingSystem.IsWindows()).IsFalse();
    }

    /// <summary>The user is told that the firewall is in the way, and it opens with the user's permission.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UserIsAsked()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        store.SaveSettings(new() { DefaultFolder = folder.Path });
        var firewall = new FakeAccess { Status = FirewallStatus.Closed(Port, isPublic: true), IsAllowed = false };
        var access = new AccessViewModel(firewall, folder.Path, isEmbedded: true);

        // Nobody can connect anyway, so the firewall does not matter.
        await access.CheckAsync();
        await Assert.That(access.IsBlocked).IsFalse();

        store.SaveSettings(new() { DefaultFolder = folder.Path, Address = NodeSettings.AnyAddress });
        await access.CheckAsync();
        await Assert.That(access.CanOpen).IsTrue();
        await Assert.That(access.Advice).Contains("public").And.Contains("47821");

        await access.OpenAsync();
        await Assert.That(access.IsBlocked).IsTrue();
        await Assert.That(access.Message).IsEqualTo(FakeAccess.Refusal);

        firewall.IsAllowed = true;
        await access.OpenAsync();
        await Assert.That(firewall.Opened).IsEqualTo((Port, true));
        await Assert.That(access.IsBlocked).IsFalse();
        await Assert.That(access.Message).Contains("lets other computers connect");
    }

    /// <summary>A code is only called good when the node answers and the firewall is open.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CodeIsChecked()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        store.SaveSettings(new() { DefaultFolder = folder.Path, Address = NodeSettings.AnyAddress });
        var firewall = new FakeAccess();
        var masters = new LocalMastersViewModel(folder.Path, new(firewall, folder.Path, isEmbedded: true));
        await masters.CreateCodeAsync();
        await Assert.That(masters.Message).IsEqualTo("The code works once, for 10 minutes.");

        firewall.Status = FirewallStatus.Closed(Port, isPublic: false);
        await masters.CreateCodeAsync();
        await Assert.That(masters.Message).Contains("may not get through");

        firewall.Problem = "No node answers.";
        await masters.CreateCodeAsync();
        await Assert.That(masters.Message).IsEqualTo(firewall.Problem);

        store.SaveSettings(new() { DefaultFolder = folder.Path });
        await masters.CreateCodeAsync();
        await Assert.That(masters.Message).Contains("Only this computer");
    }

    /// <summary>The command of the node refuses what it does not know before it changes anything.</summary>
    /// <param name="option">The option.</param>
    /// <param name="value">What follows it.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("shut", "")]
    [Arguments("open", "everything")]
    [Arguments("open", "0")]
    [Arguments("open", "70000")]
    internal async Task UnknownOptionsAreRefused(string option, string value)
    {
        await using var output = new StringWriter();
        await Assert.That(async () => await FirewallCommand.RunAsync(new[] { option, value }, output)).Throws<InvalidOperationException>();
    }

    /// <summary>Checks whether rules let other computers call the program.</summary>
    /// <param name="networks">The networks this computer is in.</param>
    /// <param name="isPrivate">Whether only the network of Tailscale matters.</param>
    /// <param name="rules">The rules.</param>
    /// <returns>Whether they do.</returns>
    private static bool IsOpen(FirewallNetworks networks, bool isPrivate, params string[] rules)
    {
        List<FirewallRule> known = [];
        foreach (var text in rules)
        {
            if (FirewallRule.Read(text, Port) is { } rule)
            {
                known.Add(rule);
            }
        }

        return FirewallRules.FindClosed(known, Program, FirewallRules.FindRelevant(networks, isPrivate), isPrivate) == FirewallNetworks.None;
    }
}
