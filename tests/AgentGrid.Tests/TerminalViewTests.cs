// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Terminals;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Runs the Master and split terminal against an isolated node.</summary>
internal sealed class TerminalViewTests
{
    /// <summary>The Claude option shown in project terminals.</summary>
    private const string ClaudeLabel = "Claude CLI";

    /// <summary>The Copilot option shown in project terminals.</summary>
    private const string CopilotLabel = "GitHub Copilot CLI";

    /// <summary>The initial shell selection.</summary>
    private const string DefaultShell = "default";

    /// <summary>Checks discovery labels and direct launch without interpreting text as a command.</summary>
    /// <returns>The isolated session.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SelectProvider() => HeadlessApp.RunAsync(static async () =>
    {
        using var project = new TestFolder();
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Catalog.Length > 0);
        var model = new TerminalViewModel(master.Link, project.Path, static _ => { });
        model.AddPane();
        model.AddPane();
        var pane = model.Panes[0];
        await pane.DiscoverAsync();
        await Assert.That(pane.Status).Contains("node owner");
        await Assert.That(pane.Shells).DoesNotContain(ClaudeLabel);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var executable = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh";
        var profiles = CliLaunch.Discover(command => command is "codex" or "claude" or "copilot" ? executable : null);
        pane.AddPrograms(profiles);
        pane.AddPrograms(profiles);
        await Assert.That(pane.Shells).Contains(ClaudeLabel);
        await Assert.That(pane.Shells).Contains("Codex CLI");
        await Assert.That(pane.Shells).DoesNotContain("Gemini CLI");
        pane.Shell = CopilotLabel;
        await Assert.That(pane.Profile?.Name).IsEqualTo("copilot");
        await Assert.That(pane.LaunchHint).IsEqualTo(executable);
        await Assert.That(pane.Attached).IsFalse();
        await Assert.That(pane.ShowQuickCommands).IsFalse();
        await Assert.That(model.Panes[1].Shell).IsEqualTo(DefaultShell);
        try
        {
            await pane.StartAsync();
            await Assert.That(pane.CanSend).IsTrue();
            pane.Shell = DefaultShell;
            await Assert.That(pane.Shell).IsEqualTo(CopilotLabel);
            pane.Input = "echo ready > ready.txt";
            await pane.SendAsync();
            await Wait.UntilAsync(() => File.Exists(Path.Combine(project.Path, "ready.txt")));
        }
        finally
        {
            await model.CloseAsync();
        }

        pane.AddPrograms([]);
        await Assert.That(pane.Shell).IsEqualTo(DefaultShell);
        await Assert.That(pane.Profile).IsNull();
        await Assert.That(pane.ShowQuickCommands).IsTrue();
    });

    /// <summary>Restarting exited shells must leave capacity for other projects.</summary>
    /// <returns>The real shell check.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RestartAfterExitReleasesShell() => HeadlessApp.RunAsync(static async () =>
    {
        const int SessionLimit = 8;
        const int PollMilliseconds = 50;
        using var project = new TestFolder();
        using var other = new TestFolder();
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Catalog.Length > 0);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        TerminalConsent.Set(node.Folder, other.Path, string.Empty, true);
        var pane = new TerminalPaneViewModel(master.Link, project.Path, static _ => { });
        var second = new TerminalPaneViewModel(master.Link, other.Path, static _ => { });
        try
        {
            await second.StartAsync();
            await Assert.That(second.CanSend).IsTrue();
            using var timeout = new CancellationTokenSource(Wait.Patience);
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(PollMilliseconds));
            for (var index = 0; index < SessionLimit; index++)
            {
                await pane.StartAsync();
                await Assert.That(pane.CanSend).IsTrue();
                pane.Input = "exit";
                await pane.SendAsync();
                while (pane.Attached)
                {
                    _ = await timer.WaitForNextTickAsync(timeout.Token);
                    await pane.ReadAsync();
                }

                await Assert.That(pane.CanChoose).IsTrue();
            }

            await Assert.That(pane.CanReconnect).IsFalse();
            second.Input = "echo alive > second.txt";
            await second.SendAsync();
            await Wait.UntilAsync(() => File.Exists(Path.Combine(other.Path, "second.txt")));
        }
        finally
        {
            await pane.CloseAsync();
            await second.CloseAsync();
        }
    });

    /// <summary>Launches installed CLI programs through the actual project selector without sending a prompt.</summary>
    /// <returns>The live checks.</returns>
    [Test]
    [Explicit]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InstalledProviders() => HeadlessApp.RunAsync(static async () =>
    {
        using var project = new TestFolder();
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Catalog.Length > 0);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var model = new TerminalViewModel(master.Link, project.Path, static _ => { });
        var terminal = new TerminalWindow(model);
        terminal.Show();
        try
        {
            var pane = model.Panes[0];
            await Wait.UntilAsync(() => pane.Shells.Contains(CopilotLabel));
            var selector = terminal.FindDescendantOfType<ComboBox>()!;
            selector.SelectedItem = CopilotLabel;
            await Pictures.SaveAsync(terminal, "terminal-provider");
            foreach (var label in new[] { ClaudeLabel, "Codex CLI", CopilotLabel })
            {
                selector.SelectedItem = label;
                await Assert.That(pane.Shell).IsEqualTo(label);
                await Assert.That(pane.Attached).IsFalse();
                await pane.StartAsync();
                await Assert.That(pane.Attached).IsTrue();
                await Wait.UntilAsync(() => pane.Output.Length > 0 || !pane.Attached);
                await Assert.That(pane.Output).IsNotEmpty();
                await Assert.That(pane.Live).IsTrue();
                await Pictures.SaveAsync(terminal, $"live-{label.Split(' ')[0]}");
                await Assert.That(pane.Attached).IsTrue();
                await pane.CloseAsync();
            }
        }
        finally
        {
            terminal.Close();
            await Wait.UntilAsync(() => !terminal.IsVisible);
        }
    });

    /// <summary>Switching views while input is in flight preserves each key and the submitted draft.</summary>
    /// <returns>The isolated shell checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OrderedTerminalInput() => HeadlessApp.RunAsync(static async () =>
    {
        using var project = new TestFolder();
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Catalog.Length > 0);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var pane = new TerminalPaneViewModel(master.Link, project.Path, static _ => { });
        await pane.StartAsync();
        try
        {
            var prefix = pane.TypeAsync("echo first > first.txt");
            pane.ToggleScreen();
            var enter = pane.KeyAsync("\r");
            pane.ToggleScreen();
            var next = pane.TypeAsync("echo second > second.txt\r");
            pane.ToggleScreen();
            pane.Input = "echo third > third.txt";
            await Task.WhenAll(prefix, enter, next, pane.SendAsync());
            await Assert.That(pane.Input).IsEmpty();
            await Wait.UntilAsync(() => File.Exists(Path.Combine(project.Path, "third.txt")));
            await Assert.That(File.Exists(Path.Combine(project.Path, "first.txt"))).IsTrue();
            await Assert.That(File.Exists(Path.Combine(project.Path, "second.txt"))).IsTrue();
        }
        finally
        {
            await pane.CloseAsync();
        }
    });

    /// <summary>Output queued before the split uses cursor addresses from the original screen.</summary>
    /// <returns>The visible lines after the resize.</returns>
    [Test]
    internal async Task PendingOutputDuringResize()
    {
        const int width = 52;
        const int height = 13;
        const int originalWidth = 100;
        const int originalHeight = 24;
        const int resultRow = 2;
        const string prompt = @"C:\Users\guest\AppData\Local\Temp\ag-pty-mjjhqv1p.u1r\SampleProject>";
        using var screen = new XTerm.Terminal(new XTerm.Options.TerminalOptions { Cols = originalWidth, Rows = originalHeight });
        screen.Write(prompt);
        TerminalPaneViewModel.ApplyFrame(
            screen,
            new() { Output = $"\u001b[1;69Hecho right-249\r\nright-249\r\n{prompt}" },
            new("resize") { Columns = width, Rows = height },
            windowsShell: true);
        var buffer = screen.Buffer;
        await Assert.That(buffer.GetLine(1)!.TranslateToString(true)).IsEqualTo($"{prompt[width..]}echo right-249");
        await Assert.That(buffer.GetLine(resultRow)!.TranslateToString(true)).IsEqualTo("right-249");
        await Assert.That(buffer.GetLine(buffer.Y)!.TranslateToString(true)).IsEqualTo(prompt[width..]);
    }

    /// <summary>Replays a ConPTY prompt that moves without any repaint after the split closes.</summary>
    /// <returns>The prompt and caret checks.</returns>
    [Test]
    internal async Task ReflowWindowsPrompt()
    {
        const int promptRow = 4;
        const int narrow = 31;
        const int wide = 65;
        const int height = 11;
        const string prompt = @"C:\Users\guest\AppData\Local\Temp\ag-pty-mjjhqv1p.u1r\SampleProject>";
        using var screen = new XTerm.Terminal(new XTerm.Options.TerminalOptions { Cols = narrow, Rows = height });
        screen.Write($"Microsoft Windows [Version 10.0.26300.10253]\r\n(c) Microsoft Corporation. All rights reserved.\r\n\r\n{prompt}");
        TerminalPaneViewModel.ResizeWindowsShell(screen, wide, height);
        var buffer = screen.Buffer;
        await Assert.That(buffer.X).IsEqualTo(prompt.Length - wide);
        await Assert.That(buffer.Y).IsEqualTo(promptRow);
        screen.Write("\u001b[5;4Hecho wide\u001b[5;13H");
        await Assert.That(buffer.GetLine(buffer.Y)!.TranslateToString(true)).IsEqualTo("ct>echo wide");
        TerminalPaneViewModel.ResizeWindowsShell(screen, narrow, height);
        await Assert.That(buffer.GetLine(buffer.Y)!.TranslateToString(true)).IsEqualTo("oject>echo wide");
        await Assert.That(buffer.X).IsEqualTo("oject>echo wide".Length);
    }

    /// <summary>Exercises a real shell and verifies VT redraws across chunk and view boundaries.</summary>
    /// <returns>The isolated session.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LiveScreen() => HeadlessApp.RunAsync(static async () =>
    {
        using var project = new TestFolder();
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await Wait.UntilAsync(() => master.Catalog.Length > 0);
        TerminalConsent.Set(node.Folder, project.Path, string.Empty, true);
        var model = new TerminalViewModel(master.Link, project.Path, static _ => { });
        model.AddPane();
        var pane = model.Panes[0];
        pane.RefreshShells(["bash", "unknown"]);
        await Assert.That(pane.Shells.Contains("unknown")).IsFalse();
        pane.Shell = "bash";
        pane.RefreshShells(["cmd"]);
        await Assert.That(pane.Shell).IsEqualTo(DefaultShell);
        pane.RefreshShells(null);
        await pane.StartAsync();
        try
        {
            const int Width = 80;
            const int Height = 24;
            await pane.FitAsync(Width, Height);
            await pane.TypeAsync("echo live-terminal\r");
            await pane.ReadAsync();
            var screen = pane.Screen!;
            await Assert.That(screen.Cols).IsEqualTo(Width);
            await Assert.That(screen.Rows).IsEqualTo(Height);
            screen.Write("\u001b[2J\u001b[HHeader\u001b[24;1H\u001b[38;2;255;");
            screen.Write("0;0m>\u001b[0m draft");
            var buffer = screen.Buffer;
            var bottom = buffer.GetLine(buffer.YBase + screen.Rows - 1)!;
            await Assert.That(bottom[0].Content).IsEqualTo(">");
            await Assert.That(bottom[0].Attributes.GetFgColor()).IsEqualTo(0xFF0000);
            pane.ToggleScreen();
            screen.Write("\r\u001b[2Knew");
            pane.ToggleScreen();
            await Assert.That(pane.Screen).IsSameReferenceAs(screen);
            await Assert.That(bottom[0].Content).IsEqualTo("n");
            await Assert.That(buffer.GetLine(buffer.YBase)![0].Content).IsEqualTo("H");
            screen.Write("\u001b[?1049h\u001b[Hother\u001b[?1049l");
            await Assert.That(screen.Buffer.GetLine(screen.Buffer.YBase)![0].Content).IsEqualTo("H");
        }
        finally
        {
            await pane.CloseAsync();
        }

        await Assert.That(pane.HasScreen).IsFalse();
    });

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
            await first.ReadAsync();
            await Assert.That(first.Status).Contains("node owner");
            await Assert.That(first.CanReconnect).IsFalse();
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
            await CollapseAsync(terminal, model);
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

    /// <summary>Opens two project windows on the same node and verifies their working directories and drafts.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ProjectWindows() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var left = new TestFolder();
        using var right = new TestFolder();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var first = new ProjectInfo(Guid.NewGuid(), "Compiler", string.Empty, [new(node.Settings.Id, left.Path)]);
        var second = new ProjectInfo(Guid.NewGuid(), "Editor", string.Empty, [new(node.Settings.Id, right.Path)]);
        var store = new MasterStore(folder.Path);
        store.Save(new() { Projects = [first, second], ProjectId = first.Id });
        var local = new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint);
        await using var main = new MainViewModel(store, store.Load(), themes, local, AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Hosts[0].IsOnline);
        TerminalConsent.Set(node.Folder, left.Path, string.Empty, true);
        TerminalConsent.Set(node.Folder, right.Path, string.Empty, true);
        var view = new ProjectView { DataContext = main.Projects.Selected };
        var owner = new Window { DataContext = main, Content = view };
        owner.Show();
        try
        {
            view.OnTerminal(null, new());
            var one = (TerminalWindow)owner.OwnedWindows[0];
            var a = ((TerminalViewModel)one.DataContext!).Panes[0];
            await a.StartAsync();
            main.Projects.Selected = main.Projects.Items[2];
            view.DataContext = main.Projects.Selected;
            view.OnTerminal(null, new());
            var two = (TerminalWindow)owner.OwnedWindows[1];
            var b = ((TerminalViewModel)two.DataContext!).Panes[0];
            await b.StartAsync();
            a.Input = "echo compiler > compiler.txt";
            b.Input = "echo editor > editor.txt";
            await Task.WhenAll(a.SendAsync(), b.SendAsync());
            await Wait.UntilAsync(() => File.Exists(Path.Combine(left.Path, "compiler.txt")) && File.Exists(Path.Combine(right.Path, "editor.txt")));
            await Assert.That(File.Exists(Path.Combine(left.Path, "editor.txt"))).IsFalse();
            await Assert.That(File.Exists(Path.Combine(right.Path, "compiler.txt"))).IsFalse();
            a.UseOutput("wrong-project");
            b.UseOutput("right-project");
            await Assert.That(main.Composer.Prompt).DoesNotContain("wrong-project");
            await Assert.That(main.Composer.Prompt).Contains("right-project");
            one.Close();
            await Wait.UntilAsync(() => owner.OwnedWindows.Count == 1);
            await Assert.That(b.Attached).IsTrue();
        }
        finally
        {
            while (owner.OwnedWindows.Count > 0)
            {
                var count = owner.OwnedWindows.Count;
                owner.OwnedWindows[0].Close();
                await Wait.UntilAsync(() => owner.OwnedWindows.Count < count);
            }

            owner.Close();
        }
    });

    /// <summary>Checks that background reads never disable an active terminal's buttons.</summary>
    /// <param name="pane">The live shell.</param>
    /// <returns>The control state checks.</returns>
    private static async Task CheckIdleControlsAsync(TerminalPaneViewModel pane)
    {
        var changes = new List<string>();
        void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (ReferenceEquals(sender, pane) && args.PropertyName is nameof(pane.CanSend) or nameof(pane.CanSubmit) or nameof(pane.CanReconnect))
            {
                changes.Add(args.PropertyName);
            }
        }

        pane.PropertyChanged += Changed;
        try
        {
            var read = pane.ReadAsync();
            await Assert.That(pane.CanSend && pane.CanSubmit && pane.CanReconnect).IsTrue();
            await read;
            await pane.ReadAsync();
            await Assert.That(changes).IsEmpty();
        }
        finally
        {
            pane.PropertyChanged -= Changed;
        }
    }

    /// <summary>Returns to one shell during polling and repeats with an idle split.</summary>
    /// <param name="terminal">The project window.</param>
    /// <param name="model">The two running panes.</param>
    /// <returns>The checks.</returns>
    private static async Task CollapseAsync(TerminalWindow terminal, TerminalViewModel model)
    {
        var first = model.Panes[0];
        var second = model.Panes[1];
        await CheckIdleControlsAsync(first);
        await second.KeyAsync("\r");
        await Assert.That(second.CanSend).IsTrue();
        foreach (var child in terminal.GetVisualDescendants())
        {
            if (child is not TerminalSurface target || target.DataContext != second)
            {
                continue;
            }

            await Assert.That(target.Focus()).IsTrue();
            break;
        }

        await AssertLiveFocusAsync(terminal, second);
        first.ToggleScreen();
        await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
        await AssertLiveFocusAsync(terminal, second);
        var splitColumns = second.Screen!.Cols;
        var pending = model.ReadAsync();
        ClickClosePane(terminal, first);
        await Wait.UntilAsync(() => model.CanSplit);
        await pending;
        await Assert.That(model.CanSplit).IsTrue();
        await Assert.That(model.Panes[0]).IsSameReferenceAs(second);
        await Assert.That(first.Attached).IsFalse();
        await Assert.That(second.Attached).IsTrue();
        await AssertLiveFocusAsync(terminal, second);
        await Wait.UntilAsync(() => second.Screen!.Cols > splitColumns);
        model.AddPane();
        terminal.UpdateLayout();
        ClickClosePane(terminal, model.Panes[1]);
        await Wait.UntilAsync(() => model.CanSplit);
        await AssertLiveFocusAsync(terminal, second);
        await Assert.That(model.Panes.Count).IsEqualTo(1);
        await Assert.That(second.CanRemove).IsFalse();
        await Pictures.SaveAsync(terminal, "terminal-single");
    }

    /// <summary>Checks that input can continue in the remaining shell without a click.</summary>
    /// <param name="terminal">The project window.</param>
    /// <param name="remaining">The surviving pane.</param>
    /// <returns>The checks.</returns>
    private static async Task AssertLiveFocusAsync(TerminalWindow terminal, TerminalPaneViewModel remaining)
    {
        var focused = terminal.FocusManager!.GetFocusedElement();
        await Assert.That(focused).IsTypeOf<TerminalSurface>();
        await Assert.That(((TerminalSurface)focused!).DataContext).IsSameReferenceAs(remaining);
    }

    /// <summary>Invokes the visible close button in the requested pane.</summary>
    /// <param name="terminal">The project window.</param>
    /// <param name="pane">The running pane.</param>
    /// <exception cref="InvalidOperationException">The button was missing.</exception>
    private static void ClickClosePane(TerminalWindow terminal, TerminalPaneViewModel pane)
    {
        foreach (var child in terminal.GetVisualDescendants())
        {
            if (child is not Button { Content: "Close pane", IsEffectivelyVisible: true, IsEffectivelyEnabled: true } button || button.DataContext != pane)
            {
                continue;
            }

            _ = button.Focus();
            button.RaiseEvent(new(Button.ClickEvent));
            return;
        }

        throw new InvalidOperationException("Missing Close pane button.");
    }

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

            await Assert.That(first.Live).IsTrue();
            first.ToggleScreen();
            await Assert.That(first.Live).IsFalse();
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
