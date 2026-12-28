// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests that the user can change a running task and line up the next ones.</summary>
internal sealed class SteerTests
{
    /// <summary>The name of the host.</summary>
    private const string Host = "Studio PC";

    /// <summary>What the user adds to the running task.</summary>
    private const string Message = "Use blue";

    /// <summary>A task that never ends by itself.</summary>
    private const string Endless = "endless";

    /// <summary>The first task of the queue.</summary>
    private const string Second = "second";

    /// <summary>The last task of the queue.</summary>
    private const string Third = "third";

    /// <summary>The turns after the running task was steered and two more were done.</summary>
    private const int Total = 4;

    /// <summary>The nodes that lead.</summary>
    private static readonly int[] _first = [0];

    /// <summary>The nodes that help.</summary>
    private static readonly int[] _second = [1];

    /// <summary>Enter starts a task and follows the preference while Shift+Enter keeps editing.</summary>
    /// <param name="queues">Whether Enter queues during a running task.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EnterFollowsDefault(bool queues) => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new() { QueuesByDefault = queues }, themes, CreateLocal(node), AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        var box = window.FindControl<ComposerView>("Composer")!.FindControl<TextBox>("PromptBox")!;
        _ = box.Focus();
        window.KeyTextInput("First line");
        PressEnter(window, RawInputModifiers.Shift);
        window.KeyTextInput("Second line");
        await Assert.That(main.Composer.Prompt).Contains(Environment.NewLine);
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(0);
        node.Driver.IsStuck = true;
        PressEnter(window, RawInputModifiers.None);
        await Wait.UntilAsync(() => node.Driver.Requests.Count == 1 && main.Threads.Count == 1);
        var thread = main.Threads[0];
        await Assert.That(main.Composer.Prompt).IsEmpty();
        var attachment = Path.Combine(folder.Path, "steering.txt");
        await File.WriteAllTextAsync(attachment, "Use these attached instructions.");
        main.Composer.AddFile(attachment);
        window.KeyTextInput(Message);
        PressEnter(window, RawInputModifiers.None);
        if (queues)
        {
            await Wait.UntilAsync(() => thread.Queue.Items.Count == 1);
            await Assert.That(node.Driver.Requests.Count).IsEqualTo(1);
            await Assert.That(thread.Queue.Items[0].CanSteer).IsTrue();
            thread.Queue.Items[0].Steer();
        }

        await Wait.UntilAsync(() => node.Driver.Requests.Count == 2 && !main.IsSending);
        await Assert.That(thread.Queue.HasItems).IsFalse();
        await Assert.That(node.Driver.Requests.ToArray()[1].Prompt).Contains(Message);
        await Assert.That(node.Driver.Requests.ToArray()[1].Attachments).HasSingleItem();
        await Assert.That(node.Driver.Requests.ToArray()[1].Files).HasSingleItem();
        await Assert.That(main.Composer.HasAttachments).IsFalse();
        await Assert.That(main.Composer.Prompt).IsEmpty();
        main.Stop();
        await Wait.UntilAsync(() => !thread.IsActive);
        window.Close();
    });

    /// <summary>A message ends the turn that runs, and the same conversation goes on with it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RunningTurnIsSteered()
    {
        await using var grid = await TestGrid.StartAsync(Host);
        var (master, driver) = (grid.Masters[0], grid.Nodes[0].Driver);
        driver.IsStuck = true;
        var request = grid.Create("Paint it", _first, []);
        _ = master.Link.StartTask(request);
        await Wait.UntilAsync(() => driver.Requests.Count == 1);
        driver.IsStuck = false;
        master.Link.Tell(request.TaskId, Message);
        await master.ReachAsync(request.TaskId, RunPhase.Completed);

        RunRequest[] turns = [.. driver.Requests];
        await Assert.That(turns.Length).IsEqualTo(_first.Length + 1);
        await Assert.That(turns[1].Prompt).Contains(Message);
        await Assert.That(turns[1].SessionId).IsNotEmpty();
    }

    /// <summary>The orchestrator hears the user while nodes work, and can stop the ones it does not need any more.</summary>
    /// <param name="hasStop">Whether it stops the node.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task NodesAreSteered(bool hasStop)
    {
        await using var grid = await TestGrid.StartAsync(Host, "South");
        var (master, leader, worker) = (grid.Masters[0], grid.Nodes[0].Driver, grid.Nodes[1].Driver);
        leader.Answers.Enqueue("```agentgrid\n{\"tasks\":[{\"id\":\"a\",\"node\":\"n1\",\"prompt\":\"ask\"}]}\n```");
        leader.Answers.Enqueue(hasStop ? "```agentgrid\n{\"stop\":[\"a\"]}\n```" : "Noted.");
        leader.Answers.Enqueue("All done.");
        var request = grid.Create("Paint it", _first, _second);
        _ = master.Link.StartTask(request);
        await Wait.UntilAsync(() => master.Observer.Approval > 0);
        var number = master.Observer.Approval;
        master.Link.Tell(request.TaskId, Message);
        await Wait.UntilAsync(() => leader.Requests.Count > 1);
        RunRequest[] turns = [.. leader.Requests];
        await Assert.That(turns[1].Prompt).Contains(Message);
        await Assert.That(turns[1].Prompt).Contains("# Sub-tasks that go on");
        if (!hasStop)
        {
            await Wait.UntilAsync(() => leader.Answers.Count == 1);
            master.Link.ResolveApproval(request.TaskId, number, new(IsAllowed: true, []));
        }

        await master.ReachAsync(request.TaskId, RunPhase.Completed);
        turns = [.. leader.Requests];
        await Assert.That(turns[^1].Prompt.Contains("# Result of a", StringComparison.Ordinal)).IsEqualTo(!hasStop);
        await Assert.That(worker.Requests.Count).IsEqualTo(1);
    }

    /// <summary>Tasks in the queue run one after the other. After a stop they wait for the user, and they survive a restart of the program.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task QueueRunsInOrder() => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode(Host);
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, new(), themes, CreateLocal(node), AvaloniaScheduler.Instance);
        var window = new MainWindow { DataContext = main };
        window.Show();
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        node.Driver.IsStuck = true;
        main.Composer.Prompt = Endless;
        await main.SendAsync();
        var thread = main.Threads[0];
        await Wait.UntilAsync(() => node.Driver.Requests.Count == 1);
        foreach (var prompt in (string[])["dropped", Third, Second, Message])
        {
            main.Composer.Prompt = prompt;
            await main.QueueAsync();
        }

        await Assert.That(main.Composer.Prompt).IsEmpty();
        var items = thread.Queue.Items;
        items[0].Remove();
        items[1].MoveUp();
        await Assert.That(string.Join(' ', Array.ConvertAll((QueuedTaskViewModel[])[.. items], static item => item.Prompt))).IsEqualTo($"{Second} {Third} {Message}");
        await Pictures.SaveAsync(window, "queue-light");

        node.Driver.IsStuck = false;
        main.Selected = null;
        node.Driver.Answers.Enqueue("steered");
        items[^1].Steer();
        await Wait.UntilAsync(() => node.Driver.Requests.Count == Total && !thread.IsActive && items.Count == 0);
        RunRequest[] turns = [.. node.Driver.Requests];
        await Assert.That(turns[1].Prompt).Contains(Message);
        await Assert.That(turns[^(1 + 1)].Prompt).Contains(Second);
        await Assert.That(turns[^1].Prompt).Contains(Third);
        await Assert.That(turns[^1].SessionId).IsNotEmpty();
        await Assert.That(main.Selected).IsNull();

        node.Driver.IsStuck = true;
        main.Selected = thread;
        main.Composer.Prompt = Endless;
        await main.SendAsync();
        await Wait.UntilAsync(() => node.Driver.Requests.Count == Total + 1 && thread.IsActive);
        main.Composer.Prompt = Second;
        await main.QueueAsync();
        await Assert.That(Array.ConvertAll(store.Load().Queue, static task => task.TaskId)).IsEquivalentTo(new[] { thread.TaskId });
        main.Stop();
        await Wait.UntilAsync(() => !thread.IsActive);
        await Assert.That(thread.Queue.IsHeld).IsTrue();
        await Pictures.SaveAsync(window, "queue-held-light");

        await using var other = new MainViewModel(store, store.Load(), themes, CreateLocal(node), AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => HasHeldQueue(other.Threads));

        node.Driver.IsStuck = false;
        thread.Queue.Release();
        await Wait.UntilAsync(() => !thread.IsActive && node.Driver.Requests.Count == Total + 1 + 1);
        await Assert.That(thread.Queue.HasItems).IsFalse();
        window.Close();
    });

    /// <summary>The text of an entry goes back into the box only when that is empty.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task QueueFollowsItsTask()
    {
        var run = Guid.NewGuid();
        var thread = new ThreadViewModel(new(run, IsTask: true, Guid.NewGuid(), 0, RunPhase.Running, Endless), Guid.NewGuid(), static (_, _) => { }, new NoQueues());
        thread.Queue.Add(new(Guid.Empty, Second) { IsGoal = true });
        thread.Queue.Items[0].Edit();
        await Assert.That(thread.Queue.HasItems).IsTrue();
        await Assert.That(thread.Queue.Items[0].Detail).IsEqualTo("Goal");
        var saved = new List<QueuedTask>();
        thread.Queue.Save(saved);
        await Assert.That(saved[0].TaskId).IsEqualTo(run);
    }

    /// <summary>Presses and releases Enter through the same input route as the keyboard.</summary>
    /// <param name="window">The application window.</param>
    /// <param name="modifiers">The pressed modifiers.</param>
    private static void PressEnter(Window window, RawInputModifiers modifiers)
    {
        window.KeyPress(Key.Enter, modifiers, PhysicalKey.None, null);
        window.KeyRelease(Key.Enter, modifiers, PhysicalKey.None, null);
    }

    /// <summary>Checks whether a queue waits for the user. The list may grow on another thread in the meantime.</summary>
    /// <param name="threads">The conversations.</param>
    /// <returns>Whether one does.</returns>
    private static bool HasHeldQueue(ObservableCollection<ThreadViewModel> threads)
    {
        for (var index = 0; index < threads.Count; index++)
        {
            if (threads[index].Queue is { HasItems: true, IsHeld: true })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Describes this computer without touching its real settings.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The description.</returns>
    private static LocalNode CreateLocal(TestNode node) => new(null, node.Folder, node.Settings.Id, Host, node.Endpoint)
    {
        LoadRegistry = RegistrySample.LoadAsync,
        Startup = new FakeStartup(),
        Tailnet = new FakeTailnet(),
        Access = new FakeAccess(),
    };
}
