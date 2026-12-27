// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Tests prompt instructions and the persisted default action.</summary>
internal sealed class ComposerTests
{
    /// <summary>A file on its own supplies an instruction while an empty box stays empty.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AttachmentOnlyPromptHasInstruction()
    {
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path);
        await Assert.That(composer.GetPrompt()).IsEmpty();
        var path = Path.Combine(folder.Path, "note.txt");
        await File.WriteAllTextAsync(path, "Review this");
        composer.AddFile(path);
        await Assert.That(composer.GetPrompt()).IsEqualTo("Review the attached files and describe what you find.");
        composer.Prompt = "  Read this first  ";
        await Assert.That(composer.GetPrompt()).IsEqualTo("Read this first");
        composer.Clear();
        await Assert.That(composer.GetPrompt()).IsEmpty();
    }

    /// <summary>Existing installations steer, and changing the action survives a reload.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DefaultActionIsPersisted()
    {
        using var folder = new TestFolder();
        var store = new MasterStore(folder.Path);
        await Assert.That(store.Load().QueuesByDefault).IsFalse();
        store.Save(new() { QueuesByDefault = true });
        await Assert.That(store.Load().QueuesByDefault).IsTrue();
    }

    /// <summary>A failed steering attempt returns the original entry and every attachment to its place.</summary>
    /// <returns>The test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FailedSteeringKeepsQueuedFiles() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        await using var main = new MainViewModel(new(folder.Path), new(), themes, null, AvaloniaScheduler.Instance);
        var summary = new RunSummary(Guid.NewGuid(), IsTask: true, Guid.NewGuid(), 0, RunPhase.Running, "Running");
        var thread = new ThreadViewModel(summary, Guid.NewGuid(), static (_, _) => { }, new NoQueues());
        var task = new QueuedTask(Guid.Empty, "Queued") { Files = [new("hash", "note.txt", "text/plain", 1)] };
        thread.Queue.Add(new(Guid.Empty, "Before"));
        thread.Queue.Add(task);
        var item = thread.Queue.Items[1];
        main.Steer(thread, item);
        const int originalCount = 2;
        await Assert.That(thread.Queue.Items.Count).IsEqualTo(originalCount);
        await Assert.That(thread.Queue.Items[1]).IsSameReferenceAs(item);
        await Assert.That(thread.Queue.Items[1].Task.Files).HasSingleItem();
        await Assert.That(main.Error).Contains("cannot be reached");
    });
}
