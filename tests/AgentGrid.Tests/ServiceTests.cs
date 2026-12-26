// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Xml.Linq;
using AgentGrid.Engine.Updates;
using AgentGrid.Node.Service;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the service definitions.</summary>
internal sealed class ServiceTests
{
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
}
