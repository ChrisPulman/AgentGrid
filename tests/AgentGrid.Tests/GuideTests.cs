// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AgentGrid.Tests;

/// <summary>Follows the guide in the README with the real application, and takes its pictures.</summary>
[NotInParallel]
internal sealed class GuideTests
{
    /// <summary>Fits the leader and all three worker cards beside the grid.</summary>
    private const int TaskWidth = 1560;

    /// <summary>A height that shows a whole settings page.</summary>
    private const int TallWindow = 1230;

    /// <summary>A height that shows one step of the connection.</summary>
    private const int StepWindow = 385;

    /// <summary>A height that shows a short settings page.</summary>
    private const int PageWindow = 520;

    /// <summary>A height that shows a node with its skills.</summary>
    private const int NodeWindow = 700;

    /// <summary>The size of the picture of one computer.</summary>
    private const int BusyWidth = 400;

    /// <summary>The height of the picture of one computer.</summary>
    private const int BusyHeight = 210;

    /// <summary>The space around it.</summary>
    private const int Space = 16;

    /// <summary>The free gigabytes of a busy computer.</summary>
    private const int BusyMemory = 2;

    /// <summary>The processor load of a busy computer.</summary>
    private const int BusyProcessor = 96;

    /// <summary>The folder the guide shows.</summary>
    private const string Projects = "/home/sam/Projects";

    /// <summary>The leader and the three sub-tasks of the sample.</summary>
    private const int Lanes = 4;

    /// <summary>The page of the author.</summary>
    private const string Author = "https://github.com/ChrisPulman";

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
        var originalWidth = window.Width;
        window.Width = TaskWidth;
        await grid.ReadyAsync();
        await grid.OpenProjectAsync();
        main.Composer.Prompt = GuideDriver.Prompt;
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => thread.Approvals.Count == 1 && thread.Lanes.Count == Lanes && thread.Lanes[^1].Phase == RunPhase.Completed);
        await Assert.That(thread.Main.Place).IsEqualTo("Claude Code on Studio PC");
        await Assert.That(thread.Approvals[0].Title).IsEqualTo($"{thread.Approvals[0].Lane.Assignment} asks: Run a command");
        await Pictures.SaveAsync(window, "guide-task");
        main.Theme = ThemeChoice.Dark;
        await Pictures.SaveAsync(window, "guide-task-dark");

        thread.Questions.Accept();
        grid.Release();
        await Wait.UntilAsync(() => !thread.IsActive);
        await Assert.That(thread.Main.GetAnswer()).Contains("Nothing is committed yet");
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
        project.Review.First = "9";
        project.Review.Last = "11";
        project.Review.Draft = "Please add a test that checks the build number in the health response.";
        await Pictures.SaveAsync(window, "guide-project");
        main.Theme = ThemeChoice.Dark;
        await Pictures.SaveAsync(window, "guide-project-dark");
        project.Review.Add();
        await Assert.That(project.Review.Comments).HasSingleItem();
        main.Theme = ThemeChoice.Light;
        window.Width = originalWidth;

        window.FindControl<TabControl>("Tabs")!.SelectedIndex = 0;
        project.CloseComparison();
        main.Panel.IsPinned = false;
        main.Spelling.Use(static () => new FakeSpelling());
        main.Composer.Prompt = "Please write the chekc again";
        var check = window.FindControl<ComposerView>("Composer")!.SpellCheck;
        await Wait.UntilAsync(() => check.Mistakes.Count == 1);
        await Pictures.SaveAsync(window, "guide-panel");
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
        settings.Open();
        await Pictures.SaveAsync(window, "guide-general");
        string[] links = [.. FindLinks(window)];
        await Assert.That(links).IsEquivalentTo([Author, $"{Author}/AgentGrid", $"{Author}/AgentGrid#readme"]);
        grid.Main.Spelling.Use(static () => null, static () => HunspellAdvice.Describe("ID=ubuntu", "en-GB"));
        grid.Main.Spelling.Check();
        await Pictures.SaveAsync(window, "settings-spelling");
        settings.Page = OrchestratorPage;
        (window.MinHeight, window.Height) = (0, PageWindow);
        await Pictures.SaveAsync(window, "guide-orchestrators");
        window.Height = StepWindow;
        await ConnectAsync(grid);
        var server = grid.Main.Hosts[1];
        await Wait.UntilAsync(() => server.Memory > 0 && grid.Main.Hosts[0].Memory > 0);
        window.Height = TallWindow;
        await SwitchAsync(grid);
        await UseCloudAsync(grid);
        await server.Missing.ToggleAsync();
        await Assert.That(server.Missing.IsOpen).IsTrue();
        window.Height = TallWindow;

        // The page goes to the list when it opens. The picture shows it from the start.
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
        foreach (var item in window.GetVisualDescendants())
        {
            (item as ScrollViewer)?.ScrollToHome();
        }

        await Pictures.SaveAsync(window, "guide-computers");
        await server.Missing.ToggleAsync();

        settings.Show(settings.Nodes[0]);
        var folders = settings.Nodes[0].Folders!;
        await folders.LoadAsync();
        folders.Default = Projects;
        window.Height = NodeWindow;
        settings.Nodes[0].Update(settings.Nodes[0].Agent with { NewVersion = "2.2.0", UpdateCommand = "claude update" });
        await Pictures.SaveAsync(window, "guide-node");
        await Assert.That(folders.Default).IsEqualTo(Projects);
        window.Height = TallWindow;

        // The guide shows the usual values instead of the ones of this test.
        settings.Page = LocalPage;
        var local = settings.Local!;
        var usual = new NodeSettings();
        (local.Folder, local.Port, local.MaxAgents) = (Projects, usual.Port, usual.Limits.MaxAgents);
        (local.MaxProcessor, local.ReserveMemory) = (usual.Limits.MaxCpuPercent, usual.Limits.ReserveMemoryMegabytes);
        (local.IsShared, local.IsPrivate) = (true, true);
        await Pictures.SaveAsync(window, "guide-this-computer");
    });

    /// <summary>A busy computer shows its load, and agents without usage show an empty battery.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LoadIsExplained() => HeadlessApp.RunAsync(static async () =>
    {
        await using var grid = new GuideGrid(new(BusyMemory, BusyProcessor));
        await grid.ReadyAsync();
        var host = grid.Main.Hosts[0];
        await Wait.UntilAsync(() => host.IsStrained);
        var tomorrow = new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(1));
        Spend(host.Nodes[0], AccountState.UsedUp, tomorrow);
        Spend(host.Nodes[1], AccountState.NoCredits, tomorrow);
        await Assert.That(host.Nodes[0].IsRefilling).IsTrue();
        await Assert.That(host.Nodes[1].IsRefilling).IsFalse();
        await Assert.That(host.Nodes[1].IsUsedUp).IsTrue();
        var view = new HostView { DataContext = host, Margin = new(Space) };
        var window = new Window { Width = BusyWidth, Height = BusyHeight, DataContext = grid.Main, Content = view };
        window.Show();
        await Pictures.SaveAsync(window, "guide-busy");
        window.Close();
    });

    /// <summary>Finds the addresses that the settings link to.</summary>
    /// <param name="window">The window.</param>
    /// <returns>The addresses.</returns>
    private static IEnumerable<string> FindLinks(MainWindow window)
    {
        foreach (var item in window.GetVisualDescendants())
        {
            if (item is HyperlinkButton { IsEffectivelyVisible: true } link)
            {
                yield return link.NavigateUri!.OriginalString;
            }
        }
    }

    /// <summary>Uses up the account of an agent.</summary>
    /// <param name="node">The agent.</param>
    /// <param name="state">Why it is used up.</param>
    /// <param name="until">When it has usage again.</param>
    private static void Spend(NodeViewModel node, AccountState state, DateTimeOffset until)
    {
        node.Update(new(node.InstallationId, AgentKind.Codex, node.Name, "2.1", string.Empty, [], until)
        {
            Account = state,
            Usage = [new("Weekly", UsageWindow.Full, until.ToUnixTimeSeconds(), IsForAll: true)],
        });
        node.ShowState(isOnline: true);
    }

    /// <summary>Finds a computer in the network, and changes one of the grid to Tailscale.</summary>
    /// <param name="grid">The sample.</param>
    /// <returns>A task that ends after the pictures.</returns>
    private static async Task SwitchAsync(GuideGrid grid)
    {
        grid.Neighbors.Neighbors.Add(new("192.168.1.24", 1, "CC", "Laptop", "win-x64"));
        grid.Neighbors.Neighbors.Add(new("192.168.1.31", 1, grid.Main.Hosts[1].Saved.Fingerprint, "Build server", "linux-x64"));
        grid.Main.Settings.ShowHosts();
        var nearby = grid.Main.Nearby;
        await nearby.SearchAsync();
        await Assert.That(nearby.Items.Count).IsEqualTo(grid.Neighbors.Neighbors.Count);
        await Assert.That(nearby.Items[0].CanAdd).IsFalse();
        nearby.Choose(nearby.Items[1]);
        nearby.Code = "K7QP-4M2X";
        await Pictures.SaveAsync(grid.Window, "guide-nearby");

        var network = grid.Main.Hosts[1].Network;
        await network.ToggleAsync();
        await Assert.That(network.CanSwitch).IsTrue();
        await Assert.That(network.There.CanSetUp).IsTrue();
        foreach (var item in grid.Window.GetVisualDescendants())
        {
            if (item is HostNetworkView { IsVisible: true } view)
            {
                view.BringIntoView();
            }
        }

        await Pictures.SaveAsync(grid.Window, "guide-switch");
        await network.SwitchAsync();
        await Assert.That(network.There.IsConnected).IsTrue();
        await Assert.That(network.IsFixed).IsTrue();
        await Assert.That(grid.Main.Hosts[1].Saved.Preferred).IsEqualTo("127.0.0.1");
        await Wait.UntilAsync(() => network.IsOnline);
        network.Release();
        await Assert.That(network.IsFixed).IsFalse();
        await network.ToggleAsync();
    }

    /// <summary>Shows the steps for a computer in the cloud.</summary>
    /// <param name="grid">The sample.</param>
    /// <returns>A task that ends after the picture.</returns>
    private static async Task UseCloudAsync(GuideGrid grid)
    {
        var cloud = grid.Main.Settings.Cloud;
        await cloud.ToggleAsync();
        var task = cloud.Task;
        cloud.Name = "Claude cloud";
        await Assert.That(cloud.Task).IsNotEqualTo(task).And.Contains("name='Claude cloud'");
        foreach (var item in grid.Window.GetVisualDescendants())
        {
            (item as CloudView)?.BringIntoView();
        }

        await Pictures.SaveAsync(grid.Window, "guide-cloud");
        await cloud.ToggleAsync();
        await Assert.That(cloud.IsOpen).IsFalse();
        await Assert.That(cloud.CanConfigureCodex).IsTrue();
        cloud.ShowCodex();
        await Assert.That(grid.Main.Settings.Page).IsEqualTo(LocalPage);
        await Assert.That(grid.Main.Settings.Agents!.Kind).IsEqualTo(AgentKind.Codex);
        grid.Main.Settings.ShowHosts();
    }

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
        await steps.Network.InstallAsync();
        await steps.Network.SignInAsync();
        await Pictures.SaveAsync(grid.Window, "guide-connect-3");

        // The code names the usual port.
        var before = grid.Store.LoadSettings();
        grid.Store.SaveSettings(before with { Port = new NodeSettings().Port });
        await steps.NextAsync();
        grid.Store.SaveSettings(before);
        await Assert.That(steps.Code).StartsWith($"agentgrid://{FakeTailnet.Address}:{new NodeSettings().Port}");
        await Pictures.SaveAsync(grid.Window, "guide-connect-4");
        steps.Close();
    }
}
