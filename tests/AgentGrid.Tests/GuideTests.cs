// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Follows the guide in the README with the real application, and takes its pictures.</summary>
[NotInParallel]
internal sealed class GuideTests
{
    /// <summary>A height that shows a whole settings page.</summary>
    private const int TallWindow = 1190;

    /// <summary>A height that shows one step of the connection.</summary>
    private const int StepWindow = 385;

    /// <summary>A height that shows a short settings page.</summary>
    private const int PageWindow = 520;

    /// <summary>The leader and the three sub-tasks of the sample.</summary>
    private const int Lanes = 4;

    /// <summary>The page with the orchestrators.</summary>
    private const int OrchestratorPage = 1;

    /// <summary>The page with this computer.</summary>
    private const int LocalPage = 4;

    /// <summary>A task is shared, asks for approval, and leaves its changes in the project.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SampleTaskIsDone() => HeadlessApp.RunAsync(static async () =>
    {
        await using var grid = new GuideGrid();
        var (main, window) = (grid.Main, grid.Window);
        await grid.ReadyAsync();
        await grid.OpenProjectAsync();
        main.Composer.Prompt = GuideDriver.Prompt;
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => thread.Approvals.Count == 1 && thread.Lanes.Count == Lanes && thread.Lanes[1].Phase == RunPhase.Completed);
        await Pictures.SaveAsync(window, "guide-task");

        thread.Approvals[0].Allow();
        grid.Release();
        await Wait.UntilAsync(() => !thread.IsActive);
        await Assert.That(thread.Main.GetAnswer()).Contains("Nothing is committed yet");
        main.Theme = ThemeChoice.Dark;
        await Pictures.SaveAsync(window, "guide-result");

        var project = main.Projects.Selected;
        await project.RefreshAsync();
        await Assert.That(project.Changes.Count).IsEqualTo(thread.Lanes.Count - 1);
        foreach (var change in project.Changes)
        {
            project.Change = change.Path == GuideDriver.ServiceFile ? change : project.Change;
        }

        await Wait.UntilAsync(() => project.Comparison.Length > 0);
        project.Message = "feat: add a health check";
        main.Theme = ThemeChoice.Light;
        window.FindControl<TabControl>("Tabs")!.SelectedIndex = 1;
        await Pictures.SaveAsync(window, "guide-project");
    });

    /// <summary>Every page of the settings is shown.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SettingsAreExplained() => HeadlessApp.RunAsync(static async () =>
    {
        await using var grid = new GuideGrid();
        var (settings, window) = (grid.Main.Settings, grid.Window);
        await grid.ReadyAsync();
        settings.Page = OrchestratorPage;
        settings.Open();
        (window.MinHeight, window.Height) = (0, PageWindow);
        await Pictures.SaveAsync(window, "guide-orchestrators");
        window.Height = StepWindow;
        await ConnectAsync(grid);
        var server = grid.Main.Hosts[1];
        await Wait.UntilAsync(() => server.Summary.Contains("free", StringComparison.Ordinal) && grid.Main.Hosts[0].Summary.Contains("free", StringComparison.Ordinal));
        await server.Missing.ToggleAsync();
        await Assert.That(server.Missing.IsOpen).IsTrue();
        window.Height = TallWindow;
        await Pictures.SaveAsync(window, "guide-computers");
        await server.Missing.ToggleAsync();

        settings.Show(settings.Nodes[0]);
        window.Height = PageWindow;
        await Pictures.SaveAsync(window, "guide-node");
        window.Height = TallWindow;

        // The guide shows the usual values instead of the ones of this test.
        settings.Page = LocalPage;
        var local = settings.Local!;
        var usual = new NodeSettings();
        (local.Folder, local.Port, local.MaxAgents) = ("/home/sam/Projects", usual.Port, usual.Limits.MaxAgents);
        (local.MaxProcessor, local.ReserveMemory) = (usual.Limits.MaxCpuPercent, usual.Limits.ReserveMemoryMegabytes);
        (local.IsShared, local.IsPrivate) = (true, true);
        await Pictures.SaveAsync(window, "guide-this-computer");
    });

    /// <summary>Goes through the steps that connect two computers.</summary>
    /// <param name="grid">The sample.</param>
    /// <returns>A task that ends after the last step.</returns>
    private static async Task ConnectAsync(GuideGrid grid)
    {
        var settings = grid.Main.Settings;
        var steps = settings.Connect;
        settings.ShowHosts();
        steps.Open();
        steps.IsHelper = true;
        await Pictures.SaveAsync(grid.Window, "guide-connect-1");
        await steps.NextAsync();
        await Pictures.SaveAsync(grid.Window, "guide-connect-2");
        await steps.NextAsync();
        await steps.InstallAsync();
        await steps.SignInAsync();
        await Pictures.SaveAsync(grid.Window, "guide-connect-3");

        // The code names the usual port. The test never opens a port to the network, so that the firewall has nothing to ask.
        var before = grid.Store.LoadSettings();
        grid.Store.SaveSettings(before with { Port = new NodeSettings().Port });
        await steps.NextAsync();
        grid.Store.SaveSettings(before);
        await Assert.That(steps.Code).StartsWith($"agentgrid://{FakeTailnet.Address}:{new NodeSettings().Port}");
        await Pictures.SaveAsync(grid.Window, "guide-connect-4");
        steps.Close();
    }
}
