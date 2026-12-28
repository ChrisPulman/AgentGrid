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
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises the Master editor over a real node connection.</summary>
internal sealed class BotMasterTests
{
    /// <summary>Reviews an untrusted import, executes the fixed task and opens its checkout.</summary>
    /// <returns>The headless interaction.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewsAndRuns() => HeadlessApp.RunAsync(static async () =>
    {
        await using var profile = new PreviewFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        node.Driver.Respond = Respond;
        var host = node.Settings.Id;
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var project = new ProjectInfo(Guid.NewGuid(), "Platform", repository.Remote, [new(host, repository.Root)]);
        var store = new MasterStore(profile.Path);
        store.Save(new() { Projects = [project], ProjectId = project.Id });
        var local = new LocalNode(null, node.Folder, host, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        var owner = new MainWindow { DataContext = main };
        owner.Show();
        try
        {
            await Wait.UntilAsync(() => main.Hosts[0].IsOnline && main.Hosts[0].Nodes.Count > 0);
            var window = new BotWindow(main);
            window.Show(owner);
            try
            {
                var model = (BotManager)window.DataContext!;
                await Wait.UntilAsync(() => !model.Busy);
                await ApproveAsync(model, window);
                await RunAsync(model, window, repository.Root);
                await Wait.UntilAsync(() => main.Projects.Selected.IsRepository || main.Projects.Selected.Problem.Length > 0);
                await Assert.That(main.Projects.Selected.Problem).IsEmpty();
                await Assert.That(main.Projects.Selected.IsRepository).IsTrue();
                var turn = node.Driver.Requests.ToArray()[0];
                await Assert.That(turn.WorkingDirectory).IsEqualTo(model.Selected!.Runs[0].Workspace);
                await Assert.That(turn.Instructions).Contains(model.Selected.Definition!.Persona);
                await Assert.That(turn.Prompt).Contains(model.Selected.Definition.Prompt);
                await Assert.That(main.Projects.Selected.Info.Id).IsEqualTo(model.Selected!.Runs[0].TaskId);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            owner.Close();
        }
    });

    /// <summary>Executes a scripted provider turn in the actual requested directory.</summary>
    /// <param name="request">Orchestrator turn.</param>
    /// <returns>The provider response.</returns>
    private static string Respond(RunRequest request)
    {
        File.WriteAllText(Path.Combine(request.WorkingDirectory, "report.txt"), "Ready");
        return "Report ready";
    }

    /// <summary>Checks that importing never grants automatic access.</summary>
    /// <param name="model">The node editor.</param>
    /// <param name="window">The live view.</param>
    /// <returns>The approval interaction.</returns>
    private static async Task ApproveAsync(BotManager model, BotWindow window)
    {
        await Assert.That(model.Caller).IsNotEmpty();
        var pages = window.FindControl<TabControl>("Pages")!;
        pages.SelectedIndex = 1;
        model.Ability = PermissionLevel.AutoEdit;
        model.Memory = true;
        model.Grants = model.Caller;
        model.Repeat = 1;
        model.Json = """{"name":"Release notes","persona":"Summarise changes for maintainers.","prompt":"WRITE report.txt Ready","tools":["shell"],"memory":true}""";
        model.Preview();
        await Assert.That(model.Status).Contains("Preview");
        await Assert.That(model.Ability).IsEqualTo(PermissionLevel.ReadOnly);
        await Assert.That(model.Memory).IsFalse();
        await Assert.That(model.Grants).IsEmpty();
        await Assert.That(model.Repeat).IsZero();
        await Assert.That(model.Project).IsNull();
        model.Project = model.Projects[0];
        model.Agent = model.Agents[0];
        model.Ability = PermissionLevel.AutoEdit;
        await Pictures.SaveAsync(window, "bots-create");
        model.Review();
        await Assert.That(model.Confirm.Text).Contains(model.Prompt);
        await Assert.That(model.Cards).IsEmpty();
        model.Confirm.Accept();
        await Wait.UntilAsync(() => !model.Busy);
        await Assert.That(model.Status).DoesNotContain("permission");
        await Assert.That(model.Owned).IsTrue();
        await Assert.That(pages.SelectedIndex).IsZero();
    }

    /// <summary>Checks ownership and retained changes on the real host.</summary>
    /// <param name="model">The editor.</param>
    /// <param name="window">The live view.</param>
    /// <param name="root">The original checkout.</param>
    /// <returns>The run checks.</returns>
    private static async Task RunAsync(BotManager model, BotWindow window, string root)
    {
        const int interval = 150;
        const string file = "report.txt";
        model.Ask(BotAction.Run);
        model.Confirm.Accept();
        await Wait.UntilAsync(() => !model.Busy);
        await Assert.That(model.Selected!.Runs).IsNotEmpty();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(interval));
        while (model.Selected!.Runs[0].Active)
        {
            _ = await timer.WaitForNextTickAsync(deadline.Token);
            await model.RefreshAsync();
        }

        var run = model.Selected.Runs[0];
        await Assert.That(run.Status).IsEqualTo(nameof(RunPhase.Completed));
        await Assert.That(File.Exists(Path.Combine(root, file))).IsFalse();
        await Assert.That(File.Exists(Path.Combine(run.Workspace, file))).IsTrue();
        await Pictures.SaveAsync(window, "bots-history");
        model.Ask(BotAction.TakeOver);
        model.Confirm.Accept();
        await Wait.UntilAsync(() => !model.Busy);
        await Assert.That(model.CanRun).IsFalse();
        await Assert.That(model.Open(run)).IsTrue();
    }
}
