// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Principal;
using System.Xml.Linq;
using AgentGrid.Engine.Updates;
using AgentGrid.Node.Service;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the service definitions.</summary>
internal sealed class ServiceTests
{
    /// <summary>The configured owner used by service tests.</summary>
    private const string OwnerSid = "S-1-5-21-1";

    /// <summary>The systemd unit escapes paths and restarts after a crash.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SystemdUnitIsEscaped()
    {
        var unit = SystemdInstaller.CreateUnit("/opt/my \"grid\"/agentgrid-node", "/usr/bin:/100%/bin");
        await Assert.That(unit).Contains("ExecStart=\"/opt/my \\\"grid\\\"/agentgrid-node\" run wait\n");
        await Assert.That(unit).Contains("Environment=\"PATH=/usr/bin:/100%%/bin\"");
        await Assert.That(unit).Contains("Restart=on-failure");
    }

    /// <summary>The node starts the desktop program next to it for a question, when there is one.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DesktopProgramIsCalled()
    {
        using var folder = new TestFolder();
        var program = new ProgramFolder(Path.Combine(folder.Path, ProgramFolder.NodeName), TimeProvider.System);
        await Assert.That(AppCaller.Call(program)).IsFalse();
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // A small program of Windows takes the place of the real one.
        File.Copy(Path.Combine(Environment.SystemDirectory, "hostname.exe"), Path.Combine(folder.Path, ProgramFolder.AppName));
        await Assert.That(AppCaller.Call(program)).IsTrue();
        await Task.Delay(TimeSpan.FromSeconds(1));
    }

    /// <summary>The service only gives agents the rights of an administrator when its command says so for this user.</summary>
    /// <param name="command">The command of the service.</param>
    /// <param name="expected">Whether they have them.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("\"C:\\Program Files\\AgentGrid\\agentgrid-node.exe\" service S-1-5-21-1 administrator", true)]
    [Arguments("\"C:\\Program Files\\AgentGrid\\agentgrid-node.exe\" service S-1-5-21-1", false)]
    [Arguments("\"C:\\Program Files\\AgentGrid\\agentgrid-node.exe\" service S-1-5-21-2 administrator", false)]
    internal async Task RightsAreRead(string command, bool expected)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var text = $"SERVICE_NAME: AgentGridNode\r\n        BINARY_PATH_NAME   : {command}\r\n        SERVICE_START_NAME : LocalSystem\r\n";
        await Assert.That(WindowsServiceInstaller.ReadRights(text, OwnerSid)).IsEqualTo(expected);
    }

    /// <summary>Windows accepts the user as the owner of new files.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FilesBelongToTheUser()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Duplicate | TokenAccessLevels.Query | TokenAccessLevels.Impersonate | TokenAccessLevels.AdjustDefault);
        UserProcess.OwnFiles(identity.AccessToken, identity.AccessToken);
        await Assert.That(identity.Owner).IsEqualTo(identity.User);
    }

    /// <summary>The launchd list is valid XML with the program and path.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LaunchdListIsValid()
    {
        var list = XDocument.Parse(LaunchdInstaller.CreateList("/Apps/A & B/agentgrid-node", "/usr/bin"));
        var values = new List<string>();
        foreach (var element in list.Descendants("string"))
        {
            values.Add(element.Value);
        }

        await Assert.That(values).Contains("/Apps/A & B/agentgrid-node").And.Contains("run").And.Contains("/usr/bin");
    }

    /// <summary>Service options round trip independently and preserve an exact owner.</summary>
    /// <param name="administrator">Whether agents receive administrator rights.</param>
    /// <param name="headless">Whether the node stays outside interactive sessions.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    internal async Task ServiceOptionsRoundTrip(bool administrator, bool headless)
    {
        var options = new ServiceConfiguration(OwnerSid, administrator, headless);
        var command = options.CreateCommand(@"C:\Program Files\AgentGrid\agentgrid-node.exe");
        var read = ServiceConfiguration.Read($"BINARY_PATH_NAME : {command}\r\nSERVICE_START_NAME : LocalSystem", options.UserSid);
        await Assert.That(read).IsEqualTo(options);
        await Assert.That(ServiceConfiguration.Read(command, "S-1-5-21-10")).IsNull();
        await Assert.That(ServiceConfiguration.Read(command, "S-1-5-21")).IsNull();
        await Assert.That(ServiceConfiguration.Read(command, string.Empty)).IsEqualTo(options);
        var rightsChanged = options with { IsAdministrator = !administrator };
        await Assert.That(ServiceConfiguration.Read(rightsChanged.CreateCommand("node.exe"), options.UserSid)!.IsHeadless).IsEqualTo(headless);
        var modeChanged = options with { IsHeadless = !headless };
        await Assert.That(ServiceConfiguration.Read(modeChanged.CreateCommand("node.exe"), options.UserSid)!.IsAdministrator).IsEqualTo(administrator);
        await Assert.That(ServiceConfiguration.Read(options.CreateCommand("updated-node.exe"), options.UserSid)).IsEqualTo(options);
    }

    /// <summary>Malformed or unknown service option commands are rejected.</summary>
    /// <param name="command">The invalid command.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("node.exe run S-1-5-21-1 headless")]
    [Arguments("node.exe service S-1-5-21-1 headless administrator extra")]
    [Arguments("node.exe service S-1-5-21-1 headless headless")]
    [Arguments("node.exe service S-1-5-21-1 administrator administrator")]
    [Arguments("node.exe service LocalSystem headless")]
    [Arguments("node.exe service ")]
    internal async Task InvalidServiceOptionsAreRejected(string command) =>
        await Assert.That(ServiceConfiguration.Read(command, string.Empty)).IsNull();

    /// <summary>Headless mode cannot select an interactive launch or switch after sign-in.</summary>
    /// <param name="headless">Whether headless mode is enabled.</param>
    /// <param name="away">Whether the node is outside an interactive session.</param>
    /// <param name="signedIn">Whether the owner is signed in.</param>
    /// <param name="expected">Whether to switch sessions.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true, true, true, false)]
    [Arguments(true, true, false, false)]
    [Arguments(true, false, true, false)]
    [Arguments(false, true, true, true)]
    [Arguments(false, true, false, false)]
    [Arguments(false, false, true, false)]
    internal async Task SupervisorUsesConfiguredMode(bool headless, bool away, bool signedIn, bool expected)
    {
        var options = new ServiceConfiguration(OwnerSid, false, headless);
        await Assert.That(options.ShouldSwitch(away, signedIn)).IsEqualTo(expected);
        await Assert.That(options.UseInteractiveSession).IsEqualTo(!headless);
    }

    /// <summary>An invalid mode fails before querying or changing a service.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task HeadlessChoiceIsValidated()
    {
        await using var output = new StringWriter();
        await Assert.That(await AgentGrid.Node.NodeCommands.RunAsync(["headless", "invalid"], output)).IsEqualTo(1);
        await Assert.That(output.ToString()).Contains("Choose on or off.");
    }
}
