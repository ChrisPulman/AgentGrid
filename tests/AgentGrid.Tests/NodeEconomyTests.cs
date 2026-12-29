// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace AgentGrid.Tests;

/// <summary>Checks explicit opt-in alternatives and saved node choices.</summary>
internal sealed class NodeEconomyTests
{
    /// <summary>The alternative model identifier.</summary>
    private const string SmallId = "small";

    /// <summary>Off is the default, and an explicit choice survives saved settings.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task AlternativeRoundTrips()
    {
        var agent = CreateAgent();
        var node = new NodeViewModel(Guid.NewGuid(), agent, null, static () => { });
        await Assert.That(node.EconomyModel?.Name).IsEqualTo("Off");
        await Assert.That(node.ToProfile().EconomyModel).IsEmpty();
        node.EconomyModel = Array.Find(node.EconomyModels, static choice => choice.Value == SmallId);
        var json = JsonSerializer.Serialize(new MasterSettings { Nodes = [node.ToSetup()] }, MasterJsonContext.Default.MasterSettings);
        var saved = JsonSerializer.Deserialize(json, MasterJsonContext.Default.MasterSettings)!;
        var restored = new NodeViewModel(node.HostId, agent, saved.Nodes[0], static () => { });
        await Assert.That(restored.ToProfile().EconomyModel).IsEqualTo(SmallId);
        await Assert.That(restored.ToReader(string.Empty).EconomyModel).IsEmpty();
    }

    /// <summary>A new primary resets explicit permission to switch models.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task PrimaryChangeClearsAlternative()
    {
        var node = new NodeViewModel(Guid.NewGuid(), CreateAgent(), null, static () => { });
        node.EconomyModel = Array.Find(node.EconomyModels, static choice => choice.Value == SmallId);
        node.Model = Array.Find(node.Models, static choice => choice.Value == SmallId);
        await Assert.That(node.ToSetup().EconomyModel).IsEmpty();
        await Assert.That(node.EconomyModel?.Name).IsEqualTo("Off");
        await Assert.That(Array.Exists(node.EconomyModels, static choice => choice.Value == SmallId)).IsFalse();
    }

    /// <summary>Missing models and unknown defaults never become switching targets.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RefreshRejectsUnavailableChoices()
    {
        var agent = CreateAgent();
        var node = new NodeViewModel(Guid.NewGuid(), agent, null, static () => { });
        node.EconomyModel = Array.Find(node.EconomyModels, static choice => choice.Value == SmallId);
        node.Update(agent with { Models = [agent.Models[0]] });
        await Assert.That(node.ToProfile().EconomyModel).IsEmpty();
        node.Update(agent with { Models = Array.ConvertAll(agent.Models, static model => model with { IsDefault = false }) });
        await Assert.That(node.EconomyModels.Length).IsEqualTo(1);
    }

    /// <summary>The settings picker enables and revokes the per-node permission.</summary>
    /// <returns>The UI checks.</returns>
    [Test]
    [NotInParallel]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task PickerControlsDelegation() => HeadlessApp.RunAsync(static async () =>
    {
        var node = new NodeViewModel(Guid.NewGuid(), CreateAgent(), null, static () => { });
        var view = new NodeSettingsView { DataContext = node };
        var window = new Window { Content = view };
        window.Show();
        try
        {
            foreach (var child in view.GetVisualDescendants())
            {
                if (child is Expander expander)
                {
                    expander.IsExpanded = true;
                }
            }

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var picker = view.FindControl<ComboBox>("WorkerAlternative")!;
            await Assert.That(picker.IsEffectivelyVisible).IsTrue();
            picker.SelectedIndex = 1;
            await Assert.That(node.ToProfile().EconomyModel).IsEqualTo(SmallId);
            picker.SelectedIndex = 0;
            await Assert.That(node.ToProfile().EconomyModel).IsEmpty();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Protects advanced workflows and rejects aliases of the primary or a different installation.</summary>
    /// <returns>The model checks.</returns>
    [Test]
    internal async Task ValidatesCurrentInstallation()
    {
        var agent = CreateAgent();
        var node = new NodeViewModel(Guid.NewGuid(), agent, null, static () => { });
        var profile = node.ToProfile() with { EconomyModel = SmallId, Effort = "low" };
        await Assert.That(WorkerModel.ForRoutineWork(profile, null)).IsEqualTo(profile);
        await Assert.That(WorkerModel.ForRoutineWork(profile, agent with { Id = "other" })).IsEqualTo(profile);
        await Assert.That(WorkerModel.Alternative(profile with { IsUltracode = true }, agent)).IsNull();
        var alias = agent.Models[1] with { FullId = agent.Models[0].Id };
        await Assert.That(WorkerModel.Alternative(profile, agent with { Models = [agent.Models[0], alias] })).IsNull();
        var supported = agent.Models[1] with { Efforts = [profile.Effort] };
        var selected = WorkerModel.ForRoutineWork(profile, agent with { Models = [agent.Models[0], supported] });
        await Assert.That(selected).IsEqualTo(profile with { Model = SmallId });
    }

    /// <summary>Builds a known default and one available alternative.</summary>
    /// <returns>The installed agent.</returns>
    private static AgentInstallation CreateAgent() => new(
        "fixture",
        AgentKind.Codex,
        "Codex",
        "1",
        string.Empty,
        [new("large", "Large", string.Empty, true, []), new(SmallId, "Small", string.Empty, false, [])],
        default);
}
