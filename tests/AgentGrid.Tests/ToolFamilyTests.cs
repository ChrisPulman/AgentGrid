// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;

namespace AgentGrid.Tests;

/// <summary>Tests that a skill or an MCP server is one thing, whatever name a node has for it.</summary>
internal sealed class ToolFamilyTests
{
    /// <summary>The name that both share.</summary>
    private const string Memory = "reactive-memory";

    /// <summary>Its MCP server.</summary>
    private const string Server = "cp-reactivememory-mcp-server";

    /// <summary>What agents call the two tools of a user.</summary>
    private static readonly string[] _names =
    [
        "anthropic-skills:reactive-memory", "anthropic-skills:reactive-multi-agent", Server, Memory, "reactive-memory:reactive-memory",
        "reactive-multi-agent", "reactive-multi-agent-mcp-server", "reactive-multi-agent:reactive-multi-agent", "reactivememory-mcp-server",
    ];

    /// <summary>Names that mean the same are one family, and others are not.</summary>
    /// <param name="left">A name.</param>
    /// <param name="right">Another name.</param>
    /// <param name="isSame">Whether they belong together.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Memory, Server, true)]
    [Arguments(Memory, "Reactive_Memory", true)]
    [Arguments(Memory, "anthropic-skills:reactive-memory", true)]
    [Arguments("docx", "anthropic-skills:docx", true)]
    [Arguments(Memory, "reactive-multi-agent", false)]
    [Arguments("terminal", "desktop-commander:terminal", false)]
    [Arguments("server", "mcp-server", false)]
    [Arguments(Memory, "reactive", false)]
    internal async Task FamiliesAreFound(string left, string right, bool isSame)
    {
        await Assert.That(ToolFamily.IsSame(left, right)).IsEqualTo(isSame);
        await Assert.That(ToolFamily.GetKey(left) == ToolFamily.GetKey(right)).IsEqualTo(isSame);
    }

    /// <summary>The user sees each tool once, and an agent hears the names that it has itself.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EachNodeUsesItsOwnNames()
    {
        await Assert.That(ToolFamily.Distinct(_names)).IsEquivalentTo([_names[0], _names[1]]);
        var tool = new ToolViewModel(static () => { });
        tool.Add(Server, ToolFamily.GetShortName(Server), isServer: true, "one");
        await Assert.That(tool.Name).IsEqualTo(Server);
        tool.Add(_names[0], ToolFamily.GetShortName(_names[0]), isServer: false, "one");
        tool.Add(Server, ToolFamily.GetShortName(Server), isServer: true, "two");
        await Assert.That(tool.ToString()).IsEqualTo($"{Memory}, Skill and MCP server of one, two");
        await Assert.That(tool.Names).IsEquivalentTo([Server, _names[0]]);

        var agent = new AgentInstallation("id", AgentKind.Claude, "Claude", "1", string.Empty, [], default) { Skills = [new(Memory, "Remembers")], Servers = [Server] };
        var text = new System.Text.StringBuilder();
        ToolPicker.Request(text, agent, _names);
        await Assert.That(text.ToString()).IsEqualTo($"Use {Memory} (a skill) and {Server} (an MCP server) where it helps.{Environment.NewLine}");
    }
}
