// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how the owner sets a node up.</summary>
internal sealed class SetupTests
{
    /// <summary>The name of the added agent.</summary>
    private const string Second = "Second account";

    /// <summary>The number of agents entered in the setup.</summary>
    private const int Agents = 3;

    /// <summary>A second account of the same product gets a settings folder of its own and can be switched off and removed.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentCanBeAddedAndRemoved()
    {
        var program = Environment.ProcessPath!;
        var added = SettingsEditor.AddAgent(new(), AgentKind.Codex, Second, [$"path={program}", "home=second", "A=b=c"]);
        var agent = added.Agents[0];
        await Assert.That(agent.Path).IsEqualTo(program);
        await Assert.That(agent.Environment["CODEX_HOME"]).IsEqualTo(Path.GetFullPath("second"));
        await Assert.That(agent.Environment["A"]).IsEqualTo("b=c");

        var disabled = SettingsEditor.EnableAgent(added, Second, isEnabled: false)!;
        await Assert.That(disabled.DisabledAgents.Length).IsEqualTo(1);
        await Assert.That(SettingsEditor.EnableAgent(disabled, Second, isEnabled: true)!.DisabledAgents).IsEmpty();
        await Assert.That(SettingsEditor.RemoveAgent(added, Second)!.Agents).IsEmpty();
        await Assert.That(SettingsEditor.RemoveAgent(added, "Unknown")).IsNull();
        await Assert.That(() => SettingsEditor.AddAgent(added, AgentKind.Codex, Second, [])).Throws<InvalidOperationException>();
    }

    /// <summary>Only limits that make sense are accepted.</summary>
    /// <param name="name">The limit.</param>
    /// <param name="value">The value.</param>
    /// <param name="isValid">Whether it makes sense.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("agents", 5, true)]
    [Arguments("agents", 0, false)]
    [Arguments("cpu", 101, false)]
    [Arguments("memory", 0, true)]
    [Arguments("disk", 1, false)]
    internal async Task LimitsAreChecked(string name, int value, bool isValid) =>
        await Assert.That(SettingsEditor.SetLimit(new(), name, value) is not null).IsEqualTo(isValid);

    /// <summary>The setup asks for each setting and keeps what is not answered.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SetupKeepsWhatIsNotAnswered()
    {
        var before = new NodeSettings { Name = "Old", DefaultFolder = "folder" };
        await using var output = new StringWriter();
        using var input = new StringReader($"New\n\nyes\nyes\n\n{Agents}\nFull\nalways\n");

        var after = await new SetupWizard(output, input, new FakeTailnet()).AskAsync(before);

        await Assert.That(after.Name).IsEqualTo("New");
        await Assert.That(after.DefaultFolder).IsEqualTo("folder");
        await Assert.That(after.Address).IsEqualTo("0.0.0.0");
        await Assert.That(after.Limits.MaxAgents).IsEqualTo(Agents);
        await Assert.That(after.Limits.MaxPermission).IsEqualTo(PermissionLevel.Full);
        await Assert.That(after.IsPrivate).IsTrue();
        await Assert.That(output.ToString()).Contains(FakeTailnet.Link.ToString()).And.Contains(FakeTailnet.Name);
        await Assert.That(after.Awake).IsEqualTo(AwakeMode.Always);
        await Assert.That(after.DisabledAgents).IsEmpty();
        await Assert.That(after.Id).IsEqualTo(before.Id);
    }
}
