// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks that every action tells the user what happens and how it ended.</summary>
[NotInParallel]
internal sealed class FeedbackTests
{
    /// <summary>The name of the user's computer.</summary>
    private const string Studio = "Studio PC";

    /// <summary>The name of the other computer.</summary>
    private const string Server = "Build server";

    /// <summary>A skill that both computers have.</summary>
    private const string Skill = "painting";

    /// <summary>How often a test looks for agents.</summary>
    private const int MaxSearches = 100;

    /// <summary>The time between two searches.</summary>
    private static readonly TimeSpan _pause = TimeSpan.FromMilliseconds(100);

    /// <summary>The user hears that a computer looks for agents, and what it found.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SearchTellsItsResult() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var host = main.Hosts[0];
        await Assert.That(host.SearchText).IsEmpty();
        node.Driver.Skills.Add(new(Skill, "Paints a picture"));
        var search = host.RefreshAsync();
        await Assert.That(host.IsSearching).IsTrue();
        await Assert.That(host.SearchText).Contains("Looking for agents");
        await search;
        await Assert.That(host.IsSearching).IsFalse();
        await Assert.That(host.SearchText).Contains("1 agent found at").And.Contains($"1 ready: Agent of {Studio}");

        // The answer comes after the list, so the new skill is there already.
        await Assert.That(main.Settings.Nodes[0].Tools.Summary).Contains("1 skill");

        // An agent that is gone is not found any more. The host needs a moment to see its new settings.
        node.Store.SaveSettings(node.Settings with { Agents = [] });
        for (var count = 0; host.Nodes.Count > 0 && count < MaxSearches; count++)
        {
            await Task.Delay(_pause);
            await host.RefreshAsync();
        }

        await Assert.That(host.SearchText).StartsWith("No agent found");
        await Assert.That(main.Orchestrators).IsEmpty();
    });

    /// <summary>The settings of a node stay as they are when the user only looks at them, also what the agent does not offer at the moment.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LookingChangesNothing() => HeadlessApp.RunAsync(static async () =>
    {
        const string Effort = "max";
        var saved = 0;
        var nodes = Array.ConvertAll<string, NodeViewModel>([Studio, Server], name =>
        {
            var agent = new AgentInstallation(name, AgentKind.Claude, name, "1.0", string.Empty, [new($"of {name}", name, string.Empty, IsDefault: false, ["low"])], default);
            var setup = new NodeSetup(Guid.Empty, name, $"of {name}", Effort, PermissionLevel.Supervised, string.Empty, string.Empty, IsWorker: true, 0);
            return new(Guid.Empty, agent, setup, () => saved++);
        });
        var window = new Window { Content = new NodeSettingsView { DataContext = nodes[0] } };
        window.Show();
        foreach (var node in (NodeViewModel[])[nodes[1], nodes[0], nodes[1]])
        {
            ((Control)window.Content).DataContext = node;
            window.UpdateLayout();
            await Assert.That(node.Model!.Name).IsEqualTo(node.Name);
            await Assert.That(node.Effort!.Value).IsEqualTo(Effort);
            await Assert.That(node.ToSetup().Effort).IsEqualTo(Effort);
        }

        await Assert.That(saved).IsEqualTo(0);
        window.Close();
    });

    /// <summary>The list of agents that can be installed comes into view when it opens below the end of the window.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OpenedListIsVisible() => HeadlessApp.RunAsync(static async () =>
    {
        const double Above = 900;
        const double Size = 400;
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var missing = new MissingAgentsViewModel(master.Link);
        var panel = new StackPanel();
        panel.Children.Add(new Border { Height = Above });
        panel.Children.Add(new MissingAgentsView { DataContext = missing });
        var page = new ScrollViewer { Content = panel };
        var window = new Window { Width = Size, Height = Size, Content = page };
        window.Show();
        await missing.ToggleAsync();
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
        await Assert.That(page.Offset.Y).IsGreaterThanOrEqualTo(Above);
        window.Close();
    });

    /// <summary>The panel closes when it has opened a project, and a file without lines says so instead of an empty page.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ProjectPanelCloses() => HeadlessApp.RunAsync(static async () =>
    {
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode(Studio);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = CreateMain(node, folder, themes);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var button = window.FindControl<Button>("OpenProject")!;
        new ButtonAutomationPeer(button).Invoke();
        var finder = main.Projects.Finder;
        await Wait.UntilAsync(() => finder.Entries.Length > 0 && !finder.IsBusy);
        await Assert.That(button.Flyout!.IsOpen).IsTrue();
        finder.Folder = repository.Root;
        await finder.UseFolderAsync();
        await Assert.That(button.Flyout.IsOpen).IsFalse();

        repository.Write("empty.txt", string.Empty);
        repository.Write(TestRepository.FileName, "one\n2\nthree\n");
        var project = main.Projects.Selected;
        await Wait.UntilAsync(() => project.IsRepository);
        await project.RefreshAsync();
        project.Change = FindChange(project, TestRepository.FileName);
        await Assert.That(project.ComparisonText).Contains("Reading");
        await Wait.UntilAsync(() => project.Comparison.Length > 0);
        await Assert.That(project.ComparisonText).IsEmpty();

        // The lines stay readable while they are read again.
        var texts = new List<string>();
        project.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ProjectViewModel.ComparisonText))
            {
                texts.Add(project.ComparisonText);
            }
        };
        await project.RefreshAsync();
        await Assert.That(project.Comparison).IsNotEmpty();
        await Assert.That(texts).IsEmpty();
        project.Change = FindChange(project, "empty.txt");
        await Wait.UntilAsync(() => project.ComparisonText.StartsWith("There are no lines", StringComparison.Ordinal));
        await Assert.That(project.Comparison).IsEmpty();

        // The folder is not a repository any more, but the list still shows the file.
        Directory.Move(Path.Combine(repository.Root, ".git"), Path.Combine(repository.Root, "gone"));
        project.Change = FindChange(project, TestRepository.FileName);
        await Wait.UntilAsync(() => project.ComparisonText.Contains("not a Git repository", StringComparison.Ordinal));
        window.Close();
    });

    /// <summary>The same agent on two computers can be told apart in the list of skills.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SkillsNameTheirComputers() => HeadlessApp.RunAsync(static async () =>
    {
        await using var north = new TestNode(Studio, new SkillInfo(Skill, string.Empty));
        await using var south = new TestNode(Server, new SkillInfo(Skill, string.Empty));
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var remote = south.Endpoint;
        await using var main = CreateMain(north, folder, themes, new SavedHost(south.Settings.Id, Server, "127.0.0.1", remote.Port, remote.Fingerprint, remote.Token));
        await Wait.UntilAsync(() => main.Settings.Nodes.Count == main.Hosts.Count && main.Settings.Nodes[0].IsReady && main.Settings.Nodes[1].IsReady);
        main.ShowTools();
        await Assert.That(main.Composer.Tools).HasSingleItem();
        await Assert.That(main.Composer.Tools[0].ToString()).IsEqualTo($"{Skill}, Skill of Agent of {Studio} on {Studio}, Agent of {Server} on {Server}");
    });

    /// <summary>Creates a master for a machine.</summary>
    /// <param name="node">The node of the machine.</param>
    /// <param name="folder">Where the master keeps its settings.</param>
    /// <param name="themes">The theme.</param>
    /// <param name="hosts">The other computers.</param>
    /// <returns>The master.</returns>
    private static MainViewModel CreateMain(TestNode node, TestFolder folder, ThemeService themes, params SavedHost[] hosts)
    {
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        return new(new(folder.Path), new() { Hosts = hosts }, themes, local, AvaloniaScheduler.Instance);
    }

    /// <summary>Finds a changed file.</summary>
    /// <param name="project">The project.</param>
    /// <param name="path">The file.</param>
    /// <returns>The change.</returns>
    private static ChangeViewModel? FindChange(ProjectViewModel project, string path)
    {
        ChangeViewModel? found = null;
        foreach (var change in project.Changes)
        {
            found = change.Path == path ? change : found;
        }

        return found;
    }
}
