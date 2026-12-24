// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests;

/// <summary>Tests what the settings offer to open, to copy and to look through.</summary>
internal sealed class AdviceTests
{
    /// <summary>The page and the command are found in the texts of agents and of AgentGrid.</summary>
    /// <param name="text">The text.</param>
    /// <param name="page">The page, or an empty string.</param>
    /// <param name="command">The command, or an empty string.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("GitHub Copilot CLI was not found. Run copilot in a terminal to install it, or see https://docs.github.com/copilot/how-tos.", "https://docs.github.com/copilot/how-tos", "copilot")]
    [Arguments("Sign in to Codex on this node first. Open a terminal there and run: codex login", "", "codex login")]
    [Arguments("Open a terminal and run: grok, then type /login", "", "grok")]
    [Arguments("No installer for this system. See https://opencode.ai/docs/", "https://opencode.ai/docs/", "")]
    [Arguments("See http://example.org", "", "")]
    [Arguments("run: evil\u202Ecommand", "", "")]
    [Arguments("Everything is fine.", "", "")]
    internal async Task PageAndCommandAreFound(string text, string page, string command)
    {
        var advice = Advice.Read(text);
        await Assert.That(advice.Page?.AbsoluteUri ?? string.Empty).IsEqualTo(page);
        await Assert.That(advice.Command).IsEqualTo(command);
    }

    /// <summary>The servers come first, both groups are sorted, and the search looks at names and descriptions.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ToolsAreListed()
    {
        var agent = new AgentInstallation("a", AgentKind.Claude, "Agent", "1", string.Empty, [], default)
        {
            Skills = [new("testing", "Writes tests"), new("docs", "Writes about code")],
            Servers = ["memory"],
        };
        var tools = new ToolListViewModel();
        tools.Update(agent);
        await Assert.That(Array.ConvertAll(tools.Items, static item => item.Name)).IsEquivalentTo(["memory", "docs", "testing"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(tools.Summary).IsEqualTo("1 MCP server, 2 skills");

        // An unchanged list keeps its place on the screen.
        var before = tools.Items;
        tools.Update(agent with { Skills = [.. agent.Skills] });
        await Assert.That(ReferenceEquals(before, tools.Items)).IsTrue();

        tools.Search = "CODE";
        await Assert.That(tools.Items).HasSingleItem();
        await Assert.That(tools.Items[0].Name).IsEqualTo("docs");
        tools.Search = null;
        await Assert.That(tools.Items.Length).IsEqualTo(before.Length);
    }
}
