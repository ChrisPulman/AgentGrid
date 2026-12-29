// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace AgentGrid.Tests;

/// <summary>Checks desktop weekly availability configuration and persistence.</summary>
[NotInParallel]
internal sealed class NodeAvailabilityUiTests
{
    /// <summary>The installation identifier.</summary>
    private const string Installation = "agent";

    /// <summary>The displayed provider name.</summary>
    private const string ProviderName = "Codex";

    /// <summary>The start and end time controls.</summary>
    private const int TimePickerCount = 2;

    /// <summary>The late evening starting hour.</summary>
    private const int NightStart = 22;

    /// <summary>The morning ending hour.</summary>
    private const int NightEnd = 6;

    /// <summary>The hour selected through the desktop control.</summary>
    private const int MorningStart = 9;

    /// <summary>Settings preserve the selected days, time zone and overnight window for every dispatch profile.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task PersistsWeeklyWindow()
    {
        var agent = new AgentInstallation(Installation, AgentKind.Codex, ProviderName, string.Empty, string.Empty, [], default);
        var node = new NodeViewModel(Guid.NewGuid(), agent, null, static () => { });
        await Assert.That(node.ToSetup().Availability).IsNull();
        node.HasAvailability = true;
        node.AvailabilitySunday = false;
        node.AvailabilitySaturday = false;
        node.AvailabilityFrom = TimeSpan.FromHours(NightStart);
        node.AvailabilityTo = TimeSpan.FromHours(NightEnd);
        var expected = node.ToProfile().Availability;
        var json = JsonSerializer.Serialize(new MasterSettings { Nodes = [node.ToSetup()] }, MasterJsonContext.Default.MasterSettings);
        var saved = JsonSerializer.Deserialize(json, MasterJsonContext.Default.MasterSettings)!;
        var restored = new NodeViewModel(node.HostId, agent, saved.Nodes[0], static () => { });
        await Assert.That(restored.ToProfile().Availability).IsEqualTo(expected);
        await Assert.That(restored.ToReader(string.Empty).Availability).IsEqualTo(restored.ToProfile().Availability);
        await Assert.That(restored.AvailabilitySunday).IsFalse();
        await Assert.That(restored.AvailabilityMonday).IsTrue();
        await Assert.That(restored.IsWorker).IsTrue();
        restored.HasAvailability = false;
        await Assert.That(restored.ToSetup().Availability).IsNull();
    }

    /// <summary>Closing a weekly window keeps its roles and Grid row while changing its readiness.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ClosedWindowKeepsRoles()
    {
        var agent = new AgentInstallation(Installation, AgentKind.Codex, ProviderName, string.Empty, string.Empty, [], default);
        var setup = new NodeSetup(Guid.NewGuid(), agent.Id, string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty, true, 1)
        {
            Availability = new(0, 0, 0, TimeZoneInfo.Local.Id),
        };
        var node = new NodeViewModel(setup.HostId, agent, setup, static () => { });
        await Assert.That(node.IsReady).IsFalse();
        await Assert.That(node.IsEnabledForWork).IsTrue();
        await Assert.That(node.IsOrchestrator).IsTrue();
        await Assert.That(node.AvailabilityLabel).IsEqualTo("Outside hours");
        node.HasAvailability = false;
        await Assert.That(node.IsReady).IsTrue();
    }

    /// <summary>The desktop settings bind real time pickers to the optional window.</summary>
    /// <returns>The desktop assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SettingsExposeTimePickers() => HeadlessApp.RunAsync(static async () =>
    {
        var agent = new AgentInstallation(Installation, AgentKind.Codex, ProviderName, string.Empty, string.Empty, [], default);
        var node = new NodeViewModel(Guid.NewGuid(), agent, null, static () => { }) { HasAvailability = true };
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
            var pickers = new List<TimePicker>();
            foreach (var child in view.GetVisualDescendants())
            {
                if (child is TimePicker picker)
                {
                    pickers.Add(picker);
                }
            }

            await Assert.That(pickers.Count).IsEqualTo(TimePickerCount);
            pickers[0].SelectedTime = TimeSpan.FromHours(MorningStart);
            await Assert.That(node.ToSetup().Availability!.FromMinute).IsEqualTo((int)TimeSpan.FromHours(MorningStart).TotalMinutes);
            await Assert.That(node.AvailabilityZone.Contains(TimeZoneInfo.Local.Id, StringComparison.Ordinal)).IsTrue();
        }
        finally
        {
            window.Close();
        }
    });
}
