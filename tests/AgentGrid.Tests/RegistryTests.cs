// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests the public registry of agents.</summary>
internal sealed class RegistryTests
{
    /// <summary>Only agents that run here and have no driver of their own are listed, by name.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ListFitsThisMachine()
    {
        var agents = RegistrySample.Read();
        await Assert.That(Array.ConvertAll([.. agents], static agent => $"{agent.Id} {agent.Kind} {agent.Program} {agent.Package}"))
            .IsEquivalentTo(["antigravity-acp Antigravity agy ", "corp-coder Other uvx corp-coder==1.4", "zed-like Other npx zed-like@2.0.0"]);
        await Assert.That(agents[^1].Environment["QUIET"]).IsEqualTo("1");
        await Assert.That(agents[^1].Website).IsEqualTo("https://example.org/zed");
        await Assert.That(agents.FindAll(static agent => agent.Fits("INSTALLED"))).HasSingleItem();
    }

    /// <summary>A package is started with its tool, and an agent whose program is missing says what to install.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentIsAdded()
    {
        var agent = RegistrySample.Read()[^1];
        var program = OperatingSystem.IsWindows() ? "cmd" : "sh";
        var added = SettingsEditor.AddAgent(new(), agent with { Program = program }, "Zed").Agents[0];
        await Assert.That(added.Kind).IsEqualTo(AgentKind.Other);
        await Assert.That(added.Arguments).IsEquivalentTo(["zed-like@2.0.0", "--acp"]);
        await Assert.That(added.Environment["QUIET"]).IsEqualTo("1");
        await Assert.That(() => SettingsEditor.AddAgent(new(), agent with { Program = "not-installed-anywhere" }, "Zed")).Throws<InvalidOperationException>();
        await Assert.That(() => SettingsEditor.AddAgent(new(), agent with { Program = program }, string.Empty)).Throws<InvalidOperationException>();
    }

    /// <summary>A program of an unknown product gets its arguments, but AgentGrid cannot guess where its settings are.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnknownProductNeedsArguments()
    {
        var path = $"path={Environment.ProcessPath}";
        var added = SettingsEditor.AddAgent(new(), AgentKind.Other, "Mine", [path, "args=serve --acp"]).Agents[0];
        await Assert.That(added.Arguments).IsEquivalentTo(["serve", "--acp"]);
        await Assert.That(() => SettingsEditor.AddAgent(new(), AgentKind.Other, "Mine", [path, "home=folder"])).Throws<InvalidOperationException>();
    }
}
