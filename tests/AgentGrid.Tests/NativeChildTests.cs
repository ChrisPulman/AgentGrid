// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.VisualTree;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Exercises child routing from the Master through a running host.</summary>
[NotInParallel]
internal sealed class NativeChildTests
{
    /// <summary>Test host.</summary>
    private const string Host = "Studio";

    /// <summary>Child thread.</summary>
    private const string Worker = "worker";

    /// <summary>Script deadline.</summary>
    private const int Deadline = 5;

    /// <summary>Script connection.</summary>
    private static readonly AgentSpec _agent = new("id", AgentKind.Codex, "Codex", "git", new Dictionary<string, string>());

    /// <summary>Hiding activity affects only the task's project and leaves the live child intact.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ProjectDisplay() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        var first = new ProjectInfo(Guid.NewGuid(), "Parser", string.Empty, [new(node.Settings.Id, folder.Path)]);
        var second = new ProjectInfo(Guid.NewGuid(), "Fixtures", string.Empty, [new(node.Settings.Id, node.Folder)]);
        store.Save(new() { Projects = [first, second], ProjectId = first.Id });
        await using var main = new MainViewModel(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, Host, node.Endpoint), AvaloniaScheduler.Instance);
        var summary = new RunSummary(Guid.NewGuid(), true, node.Settings.Id, 0, RunPhase.Running, "Check syntax") { Project = first };
        var thread = new ThreadViewModel(summary, node.Settings.Id, static (_, _) => { }, main);
        main.Threads.Add(thread);
        main.Open(thread);
        var key = new LaneKey(summary.RunId, 0);
        var child = new NativeChildEvent("parser", nameof(RunPhase.Running));
        thread.Main.Apply(new(node.Settings.Id, FeedKind.Activity, key, 0, null, child.ToActivity()));
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            var panel = window.FindDescendantOfType<NativeChildrenView>()!;
            await Assert.That(panel.IsEffectivelyVisible).IsTrue();
            main.Projects.Selected.ShowSubagents = false;
            await Assert.That(panel.IsEffectivelyVisible).IsFalse();
            await Assert.That(store.Load().HiddenSubagentProjects).Contains(first.Id);
            await Assert.That(main.Projects.Find(second.Id).ShowSubagents).IsTrue();
            var failed = new NativeChildEvent(child.Id, "Failed");
            thread.Main.Apply(new(node.Settings.Id, FeedKind.Activity, key, 0, null, failed.ToActivity()));
            main.Projects.Selected.ShowSubagents = true;
            await Assert.That(panel.IsEffectivelyVisible).IsTrue();
            await Assert.That(thread.Main.ChildSummary).IsEqualTo("1 failed");
            await Assert.That(store.Load().HiddenSubagentProjects).IsEmpty();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Displays two nested children while routing a message only to the live one.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ChildPanel() => HeadlessApp.RunAsync(static async () =>
    {
        var script = new ScriptedAgent(static request => [$$$"""{"id":{{{request.GetProperty("id").GetRawText()}}},"result":{}}"""]);
        await using var process = script.Start(_agent, string.Empty, []);
        var controls = new NativeChildControls(process);
        await using var node = new TestNode(Host);
        const int Input = 720;
        const int Output = 95;
        const int ChildCount = 2;
        node.Driver.IsStuck = true;
        node.Driver.Progress = sink =>
        {
            sink.Controls = controls;
            sink.Activity(new NativeChildEvent("one", "Running") { Name = "Review parser", ControlId = controls.RegisterCodex(Worker, "active", true), CanMessage = true }.ToActivity());
            sink.Activity(new NativeChildEvent("one", string.Empty) { Text = "The parser handles empty input.", InputTokens = Input, OutputTokens = Output }.ToActivity());
            sink.Activity(new NativeChildEvent("one", string.Empty) { Tool = "Read Parser.cs" }.ToActivity());
            sink.Activity(new NativeChildEvent("two", "Failed") { ParentId = "one", Name = "Check fixtures" }.ToActivity());
        };
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, store.Load(), themes, new LocalNode(null, node.Folder, node.Settings.Id, Host, node.Endpoint), AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.Prompt = "Review parser changes and test results";
        await main.SendAsync();
        await Wait.UntilAsync(() => main.Selected?.Main.NativeChildren.Count == ChildCount);
        var thread = main.Selected!;
        await Assert.That(thread.Lanes).HasSingleItem();
        var lane = thread.Main;
        var child = lane.SelectedChild!;
        await Assert.That(child.CanFollowUp).IsTrue();
        await Assert.That(child.Transcript).Contains("empty input");
        await Assert.That(child.Tools).Contains("Parser.cs");
        await Assert.That(child.Usage).Contains("720");
        await Assert.That(lane.NativeChildren[1].Parent).IsEqualTo(child.Name);
        await Assert.That(lane.NativeChildren[1].CanStop).IsFalse();
        await ShowAsync(main);
        child.FollowUp = "Check Unicode";
        var pending = child.SendAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(Deadline));
        await Assert.That(await process.ReadMessageAsync(timeout.Token)).IsTrue();
        await Assert.That(controls.TryCodexReply(new(process.Line.Span))).IsTrue();
        await pending;
        await Assert.That(child.Message).IsEqualTo("Follow-up sent.");
        var parameters = script.Find("turn/steer")[0].GetProperty("params");
        await Assert.That(parameters.GetProperty("threadId").GetString()).IsEqualTo(Worker);
        await Assert.That(parameters.GetProperty("expectedTurnId").GetString()).IsEqualTo("active");
        controls.Remove(Worker);
        await child.StopAsync();
        await Assert.That(child.Message).Contains("unavailable");
        await Assert.That(script.Received.Count).IsEqualTo(1);
    });

    /// <summary>Saved child events retain the display text while discarding live capabilities.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SavedChildIsReadOnly()
    {
        var child = new NativeChildEvent("reviewer", "Running") { Name = "Local reviewer", CanMessage = true, ControlId = Guid.NewGuid() };
        var saved = SavedConversationEntry.From(new(Guid.NewGuid(), FeedKind.Activity, new(Guid.NewGuid(), 0), 0, null, child.ToActivity()));
        var restored = ((RunActivity)saved.CreateEvent().Value!).Child!;
        await Assert.That(restored.Name).IsEqualTo(child.Name);
        await Assert.That(restored.ControlId).IsEqualTo(Guid.Empty);
        await Assert.That(restored.CanMessage).IsFalse();
    }

    /// <summary>Unadvertised Claude messages are rejected and stop uses the native task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ClaudeControls()
    {
        var script = new ScriptedAgent(static request => [$$"""{"request_id":{{request.GetProperty("request_id").GetRawText()}},"subtype":"error"}"""]);
        await using var process = script.Start(_agent, string.Empty, []);
        var controls = new NativeChildControls(process);
        var route = controls.RegisterClaude("local", false);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(Deadline));
        await Assert.That(await controls.SendAsync(route, false, "message", timeout.Token)).Contains("unavailable");
        var pending = controls.SendAsync(route, true, string.Empty, timeout.Token);
        await Assert.That(await process.ReadMessageAsync(timeout.Token)).IsTrue();
        await Assert.That(controls.TryClaudeReply(new(process.Line.Span))).IsTrue();
        await Assert.That(await pending).Contains("declined");
        await Assert.That(script.Received.Count).IsEqualTo(1);
        var command = script.Received.ToArray()[0].GetProperty("request");
        await Assert.That(command.GetProperty("subtype").GetString()).IsEqualTo("stop_task");
        await Assert.That(command.GetProperty("task_id").GetString()).IsEqualTo("local");
    }

    /// <summary>Renders the actual selected lane.</summary>
    /// <param name="main">Master.</param>
    /// <returns>The screenshot.</returns>
    private static async Task ShowAsync(MainViewModel main)
    {
        var window = new MainWindow { DataContext = main };
        window.Show();
        try
        {
            var panel = window.FindDescendantOfType<NativeChildrenView>()!;
            await Assert.That(panel.IsVisible).IsTrue();
            const int CompactHeight = 48;
            const int MaxHeight = 300;
            window.UpdateLayout();
            await Assert.That(panel.ChildDetails.IsVisible).IsFalse();
            await Assert.That(panel.ChildPicker.IsEffectivelyVisible).IsFalse();
            await Assert.That(main.Selected!.Main.ChildSummary).IsEqualTo("1 failed · 1 active");
            await Assert.That(panel.Bounds.Height).IsGreaterThan(0).And.IsLessThanOrEqualTo(CompactHeight);
            await Pictures.SaveAsync(window, "native-compact");
            panel.InspectChild.IsChecked = true;
            window.UpdateLayout();
            await Assert.That(panel.ChildDetails.IsVisible).IsTrue();
            await Assert.That(panel.Bounds.Height).IsLessThanOrEqualTo(MaxHeight);
            await Pictures.SaveAsync(window, "native-children");
            panel.ChildPicker.SelectedIndex = 1;
            window.UpdateLayout();
            await Assert.That(ReferenceEquals(panel.ChildDetails.DataContext, panel.ChildPicker.SelectedItem)).IsTrue();
            await Pictures.SaveAsync(window, "native-observer");
            panel.ChildPicker.SelectedIndex = 0;
        }
        finally
        {
            window.Close();
        }
    }
}
