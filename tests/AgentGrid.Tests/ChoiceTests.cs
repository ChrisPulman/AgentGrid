// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests;

/// <summary>Tests the lists of models and efforts of a node.</summary>
internal sealed class ChoiceTests
{
    /// <summary>The full name of the first model.</summary>
    private const string Opus = "claude-opus-5-6";

    /// <summary>The full name of a small model without efforts.</summary>
    private const string Haiku = "claude-haiku-4-5";

    /// <summary>The effort with a name of its own.</summary>
    private const string ExtraHigh = "xhigh";

    /// <summary>The highest effort.</summary>
    private const string Max = "max";

    /// <summary>The models of the agent.</summary>
    private static readonly ModelInfo[] _models =
    [
        new("opus", "Opus 5.6", "For complex work", IsDefault: true, ["low", "medium", "high", ExtraHigh, Max]) { FullId = Opus, DefaultEffort = "medium", HasUltracode = true },
        new("claude-opus-4-6", "Opus 4.6", "For complex work", IsDefault: false, ["low", Max]) { FullId = "claude-opus-4-6", DefaultEffort = "low" },
        new(Haiku, "Haiku 4.5", "Fastest", IsDefault: false, []) { FullId = Haiku },
    ];

    /// <summary>The agent.</summary>
    private static readonly AgentInstallation _agent = new("a", AgentKind.Claude, "Claude Code", "2.1", string.Empty, _models, default);

    /// <summary>The lists show names that people know, and what the agent uses by itself.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ListsHaveNames()
    {
        var node = Create(null);
        await Assert.That(string.Join('|', node.Models.AsEnumerable())).IsEqualTo("Agent's default (Opus 5.6)|Opus 5.6|Opus 4.6|Haiku 4.5");
        await Assert.That(string.Join('|', node.Efforts.AsEnumerable())).IsEqualTo("Agent's default (Medium)|Low|Medium|High|Extra high|Max");
        await Assert.That(node.Model!.Value).IsEmpty();
        await Assert.That(node.HasUltracode).IsTrue();
        await Assert.That(node.Summary).IsEqualTo("Default model");
    }

    /// <summary>The user's choice reaches the agent, and what the model cannot do does not.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ChoiceReachesTheAgent()
    {
        var saved = 0;
        var node = Create(null, () => saved++);
        node.Model = node.Models[1];
        node.Effort = Array.Find(node.Efforts, static effort => effort.Value == ExtraHigh);
        node.IsUltracode = true;
        var profile = node.ToProfile();
        await Assert.That((profile.Model, profile.Effort, profile.IsUltracode)).IsEqualTo((Opus, ExtraHigh, true));
        await Assert.That(node.Summary).IsEqualTo("Opus 5.6, extra high effort, Ultracode");
        await Assert.That(saved).IsEqualTo(_models.Length);

        node.Model = node.Models[^1];
        profile = node.ToProfile();
        await Assert.That((profile.Model, profile.Effort, profile.IsUltracode)).IsEqualTo((Haiku, string.Empty, false));
        await Assert.That(node.HasUltracode).IsFalse();
        await Assert.That(node.Efforts).HasSingleItem();

        // The switch comes back with a model that can do it.
        node.Model = node.Models[1];
        await Assert.That(node.ToProfile().IsUltracode).IsTrue();
    }

    /// <summary>A saved choice survives another version of the agent and the time in which the agent has not answered yet.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SavedChoiceStays()
    {
        var node = Create(CreateSetup("opus", ExtraHigh));
        await Assert.That(node.Model!.Name).IsEqualTo("Opus 5.6");
        await Assert.That(node.ToSetup().Model).IsEqualTo(Opus);

        node.Update(_agent with { Models = [], Problem = AgentInstallation.Checking });
        await Assert.That((node.ToSetup().Model, node.ToSetup().Effort)).IsEqualTo((Opus, ExtraHigh));
        node.Update(_agent with { Models = [_models[1]] });
        await Assert.That(node.Model!.Value).IsEqualTo(Opus);
        await Assert.That(node.Model.Detail).Contains("does not list it");
        await Assert.That(node.ToProfile().Model).IsEqualTo(Opus);
        node.Update(_agent);
        await Assert.That((node.Model!.Name, node.Effort!.Name)).IsEqualTo(("Opus 5.6", "Extra high"));

        // The model has lost the effort: the choice is still there, but the agent does not get it.
        node.Update(_agent with { Models = [_models[0] with { Efforts = ["low"] }] });
        await Assert.That(node.ToSetup().Effort).IsEqualTo(ExtraHigh);
        await Assert.That(node.ToProfile().Effort).IsEmpty();
        await Assert.That(node.Effort!.Detail).Contains("does not have it");
    }

    /// <summary>What an older AgentGrid saved for the agent's own choice still means that.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OldDefaultIsUnderstood()
    {
        var node = Create(CreateSetup("default", string.Empty));
        await Assert.That(node.Model).IsEqualTo(node.Models[0]);
        await Assert.That(node.ToProfile().Model).IsEmpty();
    }

    /// <summary>An effort that goes on for hours says so.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExpensiveEffortsAreExplained()
    {
        var node = Create(null);
        node.Update(_agent with { Models = [new("m", "M", string.Empty, IsDefault: true, ["ultra", "persistent"])] });
        await Assert.That(node.Efforts[1].Detail).Contains("helpers");
        await Assert.That(node.Efforts[^1].Detail).Contains("for hours");
    }

    /// <summary>A node never gets more access than its owner allows, and the user hears about it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OwnerLimitsTheAccess()
    {
        var node = Create(null);
        node.HostName = "Server";
        node.Permission = PermissionLevel.Full;
        await Assert.That(node.PermissionNote).IsEmpty();
        node.MaxPermission = PermissionLevel.AutoEdit;
        await Assert.That(node.PermissionNote).Contains("Server allows at most AutoEdit");
        await Assert.That(node.ToProfile().Permission).IsEqualTo(PermissionLevel.AutoEdit);
        await Assert.That(node.ToSetup().Permission).IsEqualTo(PermissionLevel.Full);
    }

    /// <summary>A newer version of the agent can be installed when AgentGrid knows how.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NewVersionIsShown()
    {
        const string Command = "winget upgrade --id Anthropic.ClaudeCode --exact";
        var node = Create(null);
        node.HostName = "Server";
        await Assert.That(node.News.IsShown).IsFalse();
        node.Update(_agent with { NewVersion = "2.2", UpdateCommand = Command });
        await Assert.That(node.News.IsOutdated).IsTrue();
        await Assert.That(node.News.CanUpdate).IsTrue();
        await Assert.That(node.News.Text).Contains("Version 2.2 is available");
        await Assert.That(node.News.Tip).IsEqualTo($"Runs {Command} on Server");
        node.ShowState(isOnline: false);
        await Assert.That(node.News.CanUpdate).IsFalse();

        // Without a way to update it, the user reads that it has to be done there.
        node.Update(_agent with { NewVersion = "2.2" });
        await Assert.That(node.News.IsOutdated).IsTrue();
        await Assert.That(node.News.CanUpdate).IsFalse();
        await Assert.That(node.News.Text).Contains("cannot install it on Server");
    }

    /// <summary>Creates a node.</summary>
    /// <param name="setup">What was saved.</param>
    /// <param name="onChanged">Runs when there is something to save.</param>
    /// <returns>The node.</returns>
    private static NodeViewModel Create(NodeSetup? setup, Action? onChanged = null) => new(Guid.Empty, _agent, setup, onChanged ?? (static () => { }));

    /// <summary>Creates what was saved.</summary>
    /// <param name="model">The model.</param>
    /// <param name="effort">The effort.</param>
    /// <returns>The setup.</returns>
    private static NodeSetup CreateSetup(string model, string effort) =>
        new(Guid.Empty, _agent.Id, model, effort, PermissionLevel.Supervised, string.Empty, string.Empty, IsWorker: true, 0);
}
