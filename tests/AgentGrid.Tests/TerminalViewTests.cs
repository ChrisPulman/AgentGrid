// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Engine.Terminals;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Runs the Master and split terminal against an isolated node.</summary>
internal sealed class TerminalViewTests
{
    /// <summary>Runs commands in separate panes and transfers reviewed output to the prompt.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SplitTerminal() => HeadlessApp.RunAsync(static async () =>
    {
        const string firstMarker = "first-session";
        using var folder = new TestFolder();
        using var project = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1 && main.Orchestrators[0].IsReady);
        var window = new MainWindow { DataContext = main };
        window.Show();
        var model = new TerminalViewModel(main.Hosts[0].Link, project.Path, text => main.Composer.Prompt += text);
        var terminal = new TerminalWindow(model);
        terminal.Show(window);
        try
        {
            var first = model.Panes[0];
            await first.StartAsync();
            await Assert.That(first.CanSend).IsFalse();
            TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
            await first.StartAsync();
            await Assert.That(first.CanSend).IsTrue();
            model.AddPane();
            var second = model.Panes[1];
            await second.StartAsync();
            await Assert.That(model.CanSplit).IsFalse();
            first.Input = "echo first-session";
            second.Input = "echo second-session";
            var firstRead = first.ReadAsync();
            await first.SendAsync();
            await firstRead;
            var secondRead = second.ReadAsync();
            await second.SendAsync();
            await secondRead;
            await Assert.That(first.Input).IsEmpty();
            await Assert.That(second.Input).IsEmpty();
            await Wait.UntilAsync(() => first.Output.Contains(firstMarker, StringComparison.Ordinal) && second.Output.Contains("second-session", StringComparison.Ordinal));
            await Assert.That(second.Output).DoesNotContain(firstMarker);
            await ReviewAsync(terminal, first, firstMarker);
            await Assert.That(main.Composer.Prompt).Contains(firstMarker);
            await Assert.That(main.Composer.Prompt).DoesNotContain("second-session");
            await Pictures.SaveAsync(terminal, nameof(terminal));
        }
        finally
        {
            var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            terminal.Closed += (_, _) => closed.SetResult();
            terminal.Close();
            await closed.Task.WaitAsync(Wait.Patience);
            window.Close();
        }
    });

    /// <summary>Checks the pane's selection, quick action and dimension controls.</summary>
    /// <param name="terminal">The running terminal.</param>
    /// <param name="first">The first pane.</param>
    /// <param name="firstMarker">Expected selectable output.</param>
    /// <returns>The checks.</returns>
    /// <exception cref="InvalidOperationException">The first pane is missing.</exception>
    private static async Task ReviewAsync(TerminalWindow terminal, TerminalPaneViewModel first, string firstMarker)
    {
        foreach (var child in terminal.GetVisualDescendants())
        {
            if (child is not TerminalPaneView pane || pane.DataContext != first)
            {
                continue;
            }

            var transcript = pane.FindControl<TextBox>("TerminalOutput")!;
            var start = transcript.Text!.IndexOf(firstMarker, StringComparison.Ordinal);
            transcript.SelectionStart = start;
            transcript.SelectionEnd = start + firstMarker.Length;
            pane.OnUseOutput(null, new());
            pane.OnQuickCommand(new Button { Tag = "git status" }, new());
            await Assert.That(first.Input).IsEqualTo("git status");
            first.Columns = "0";
            await first.ResizeAsync();
            await Assert.That(first.Status).Contains("columns");
            first.Columns = "120";
            await first.ResizeAsync();
            return;
        }

        throw new InvalidOperationException("The first terminal pane was not displayed.");
    }
}
