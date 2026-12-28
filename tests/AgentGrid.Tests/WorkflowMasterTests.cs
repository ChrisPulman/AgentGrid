// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises the Master editor with a connected test node and real task transport.</summary>
internal sealed class WorkflowMasterTests
{
    /// <summary>Runs one child, relaunches the Master at an approval gate and completes the remaining step.</summary>
    /// <returns>The window test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ResumeTimeline() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        node.Driver.Answers.Enqueue("The plan is ready.");
        await using (var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance))
        {
            await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Orchestrators[0].IsReady);
            main.StartWorkflows();
            var workflow = main.Workflows!;
            var draft = new WorkflowWindow(workflow, main);
            draft.Show();
            var tabs = draft.FindControl<TabControl>("WorkflowTabs")!;
            tabs.SelectedIndex = 1;
            var editor = (WorkflowViewModel)draft.DataContext!;
            editor.Name = "Release readiness";
            editor.Steps[0].Name = "Review changes";
            editor.Steps[0].Prompt = "Review this change and summarize the plan.";
            editor.AddStep();
            editor.Steps[1].Name = "Prepare release notes";
            editor.Steps[1].Prompt = "Draft release notes for review.";
            editor.Steps[1].Approval = true;
            await Pictures.SaveAsync(draft, "workflow-editor");
            draft.OnCreate(draft, new());
            await Assert.That(tabs.SelectedIndex).IsZero();
            draft.Close();
            await Assert.That(workflow.Runs.Length).IsEqualTo(1);
            await Wait.UntilAsync(() => workflow.Runs[0].Phase == "Approval");
            await Assert.That(Array.Exists(workflow.Runs[0].Events, static item => item.Detail.Contains("plan is ready", StringComparison.Ordinal))).IsTrue();
        }

        await using var restored = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => restored.Orchestrators.Count == 1 && restored.Orchestrators[0].IsReady);
        var window = new MainWindow { DataContext = restored };
        window.Show();
        var timeline = new WorkflowWindow(restored.Workflows!, restored);
        timeline.Show(window);
        try
        {
            var model = (WorkflowViewModel)timeline.DataContext!;
            await Assert.That(model.CanApprove).IsTrue();
            await Assert.That(model.Instructions).Contains("Draft release notes");
            await Pictures.SaveAsync(timeline, "workflow-approval");
            node.Driver.Answers.Enqueue("Ready for publication.");
            model.Act("approve");
            await Wait.UntilAsync(() => model.SelectedRun?.Phase == "Completed");
            await Assert.That(node.Driver.Requests.Count).IsEqualTo(1 + 1);
            await Pictures.SaveAsync(timeline, "workflow-complete");
        }
        finally
        {
            timeline.Close();
            window.Close();
        }
    });
}
