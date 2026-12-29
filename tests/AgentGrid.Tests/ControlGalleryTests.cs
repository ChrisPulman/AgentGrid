// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Network;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Provides a reproducible picture inventory of Master controls and every settings section.</summary>
[NotInParallel]
internal sealed class ControlGalleryTests
{
    /// <summary>The XAML control inventory size.</summary>
    private const int ControlCount = 48;

    /// <summary>The audit viewport width.</summary>
    private const int AuditWidth = 1200;

    /// <summary>The audit viewport height.</summary>
    private const int AuditHeight = 900;

    /// <summary>Opens all 48 XAML user controls with typed application models where available.</summary>
    /// <returns>The rendered control inventory.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MasterControlGallery() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode("UX audit computer");
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint)
        {
            Access = new FakeAccess(),
            Tailnet = new FakeTailnet(),
            Startup = new FakeStartup(),
            LoadRegistry = RegistrySample.LoadAsync,
        };
        await using var main = new MainViewModel(new(folder.Path), new(), themes, local, AvaloniaScheduler.Instance);
        var owner = new MainWindow { DataContext = main };
        owner.Show();
        try
        {
            await Wait.UntilAsync(() => main.Settings.Nodes.Count > 0 && main.Settings.Nodes[0].IsReady);
            main.Composer.Prompt = "Review the sample workspace and explain its next step.";
            await main.SendAsync();
            await Wait.UntilAsync(() => main.Selected is { IsActive: false });
            await using var document = new WorkspaceResource(new("file", "audit.ipynb"), main.Projects.Selected, null, null, static _ => { });
            document.Text = """{"cells":[],"metadata":{},"nbformat":4,"nbformat_minor":5}""";
            var controls = await CreateControlsAsync(main, document, node);
            await Assert.That(controls.Length).IsEqualTo(ControlCount);
            foreach (var (name, view, model) in controls)
            {
                view.DataContext = model;
                var window = new Window { Title = name, Width = AuditWidth, Height = AuditHeight, Content = view };
                window.Show(owner);
                try
                {
                    window.UpdateLayout();
                    await Assert.That(window.Content).IsEqualTo(view);
                    await Pictures.SaveAsync(window, $"audit-control-{name}");
                }
                finally
                {
                    window.Close();
                }
            }

            main.Confirm.Cancel();
            main.Settings.Open();
            string[] sections = ["general", "orchestrators", "computers", "nodes", "this-computer", "scheduled-tasks", "imported-sessions", "notifications"];
            for (var page = 0; page < sections.Length; page++)
            {
                main.Settings.Page = page;
                owner.UpdateLayout();
                await Assert.That(owner.Settings.Sections.SelectedIndex).IsEqualTo(page);
                await Pictures.SaveAsync(owner, $"audit-control-settings-{sections[page]}");
            }
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>Creates a typed inventory without discovering or constructing views through reflection.</summary>
    /// <param name="main">The real Master.</param>
    /// <param name="document">The isolated document.</param>
    /// <param name="node">The isolated test node.</param>
    /// <returns>All XAML user controls.</returns>
    private static async Task<(string Name, UserControl View, object? Model)[]> CreateControlsAsync(MainViewModel main, WorkspaceResource document, TestNode node)
    {
        var folder = node.Folder;
        var thread = main.Selected!;
        var search = new FakeSearch();
        search.Neighbors.Add(new("127.0.0.1", node.Endpoint.Port, node.Endpoint.Fingerprint, "Build host", string.Empty));
        var nearby = new NearbyViewModel(search, static _ => string.Empty, static (_, _) => Task.FromResult((string.Empty, false)));
        await nearby.SearchAsync();
        using var offline = new TestFolder();
        new NodeStore(offline.Path).SaveSettings(new() { DefaultFolder = offline.Path, Address = NodeSettings.AnyAddress });
        var access = new AccessViewModel(new FakeAccess { Status = FirewallStatus.Closed(node.Endpoint.Port, isPublic: true) }, offline.Path, isEmbedded: true);
        await access.CheckAsync();
        await Assert.That(access.IsBlocked).IsTrue();
        await main.Hosts[0].Missing.ToggleAsync();
        var child = new NativeChildEvent("audit", "Completed") { Name = "Review workspace" };
        thread.Main.Apply(new(thread.HostId, FeedKind.Activity, new(thread.TaskId, 0), 0, null, child.ToActivity()));
        thread.Branching.Comparison.Toggle();
        main.Confirm.Ask("Review sample change", "Apply the example change to this workspace?", "Apply", static () => { });
        return Inventory(main, document, folder, nearby, access);
    }

    /// <summary>Lists controls with their intended presentation models.</summary>
    /// <param name="main">Master.</param>
    /// <param name="document">Sample file.</param>
    /// <param name="folder">Sample folder.</param>
    /// <param name="nearby">Discovery fixture.</param>
    /// <param name="access">Firewall fixture.</param>
    /// <returns>The view inventory.</returns>
    private static (string Name, UserControl View, object? Model)[] Inventory(MainViewModel main, WorkspaceResource document, string folder, NearbyViewModel nearby, AccessViewModel access)
    {
        var thread = main.Selected!;
        var host = main.Hosts[0];
        var account = main.Settings.Nodes[0];
        return
        [
            ("AccessView", new AccessView(), access),
            ("AdviceView", new AdviceView { Text = "Choose an account, review its permissions, then send your task." }, null),
            ("BranchView", new BranchView(), thread.Branching),
            ("BrowserSharingView", new BrowserSharingView(), main.Browser),
            ("CloudView", new CloudView(), main.Settings.Cloud),
            ("CodeEditor", new CodeEditor { FilePath = "Example.cs", Text = "// A safe sample document\npublic sealed class Example { }" }, null),
            ("ComparisonView", new ComparisonView(), thread.Branching.Comparison),
            ("ComposerView", new ComposerView(), main),
            ("ConfirmView", new ConfirmView(), main.Confirm),
            ("ConnectView", new ConnectView(), main),
            ("DiffView", new DiffView(), main.Projects.Selected),
            ("FolderBrowserView", new FolderBrowserView(), new FolderBrowserViewModel { Folder = folder }),
            ("HostCloudView", new HostCloudView(), host.Cloud),
            ("HostNetworkView", new HostNetworkView(), host.Network),
            ("HostSettingsView", new HostSettingsView(), host),
            ("HostView", new HostView(), host),
            ("InboxView", new InboxView(), main.Inbox),
            ("LocalNodeView", new LocalNodeView(), main.Settings),
            ("MissingAgentsView", new MissingAgentsView(), host.Missing),
            ("NativeChildrenView", new NativeChildrenView(), thread.Main),
            ("NearbyView", new NearbyView(), nearby),
            ("NodeSettingsView", new NodeSettingsView(), account),
            ("NodeStateView", new NodeStateView(), account),
            ("NodeView", new NodeView(), account),
            ("NotebookView", new NotebookView(), new NotebookPane(document, main)),
            ("ProjectExplorerView", new ProjectExplorerView(), main.Board),
            ("ProjectFinderView", new ProjectFinderView(), main.Projects.Finder),
            ("ProjectView", new ProjectView(), main.Projects.Selected),
            ("QuestionView", new QuestionView(), thread.Questions),
            ("RailView", new RailView(), main),
            ("ReplyView", new ReplyView(), new ReplyContent("<p>Sample reviewed reply</p>", "Sample reviewed reply", string.Empty, string.Empty)),
            ("ReviewCommentsView", new ReviewCommentsView(), new ReviewCommentsViewModel(static () => null, static (_, _) => Task.FromResult(false))),
            ("ScheduleView", new ScheduleView(), main.Schedule),
            ("SessionLibraryView", new SessionLibraryView(), main.Sessions),
            ("SettingsView", new SettingsView(), main),
            ("SideView", new SideView(), main),
            ("TailnetView", new TailnetView(), host.Network.Here),
            ("TaskBudgetView", new TaskBudgetView(), new TaskBudgetViewModel()),
            ("TaskListView", new TaskListView(), main.Tasks),
            ("TaskMemoryView", new TaskMemoryView(), main.Memory),
            ("TaskUsageView", new TaskUsageView(), thread.Main),
            ("TerminalPaneView", new TerminalPaneView(), new TerminalPaneViewModel(host.Link, folder, static _ => { })),
            ("ThemePicker", new ThemePicker(), main),
            ("ThreadView", new ThreadView(), thread),
            ("UsageRing", new UsageRing(), account.Usage),
            ("WorkspaceContent", new WorkspaceContent(), document),
            ("WorkspaceDock", new WorkspaceDock(), main.Board),
            ("WorkspaceStack", new WorkspaceStack(), main.Board.Left),
        ];
    }
}
