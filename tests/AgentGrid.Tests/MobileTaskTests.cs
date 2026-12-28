// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Mobile;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks mobile requests against a real connected node and desktop conversation.</summary>
[NotInParallel]
internal sealed class MobileTaskTests
{
    /// <summary>Request for one changed file.</summary>
    private const string ReadFile = "file";

    /// <summary>Read grants, stale answers, duplicate orders and path boundaries hold on the real dispatcher.</summary>
    /// <returns>The headless integration test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EnforcesTaskPermissionsAndQueueIdentity() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var theme = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(
            store,
            store.Load(),
            theme,
            new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint),
            AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        main.Composer.Prompt = $"{FakeDriver.PlanMark}{{\"tasks\":[{{\"id\":\"work\",\"title\":\"Mobile work\",\"prompt\":\"{FakeDriver.AskPrompt}\"}}]}}\n.";
        await main.SendAsync();
        var thread = main.Selected!;
        await Wait.UntilAsync(() => thread.Approvals.Count == 1);
        var device = new MobileDevice("test", "Test phone", DateTimeOffset.UnixEpoch);
        var listed = await main.HandleMobileAsync(device, new("list"), default);
        await Assert.That(listed.Tasks.Length).IsEqualTo(1);
        await Assert.That(listed.Tasks[0].NeedsAnswer).IsTrue();
        var limited = await main.HandleMobileAsync(device, new("task") { TaskId = thread.TaskId }, default);
        await Assert.That(limited.Error).IsEmpty();
        await Assert.That(limited.Detail!.Files.Length).IsEqualTo(0);
        var denied = await main.HandleMobileAsync(device, new(ReadFile) { TaskId = thread.TaskId, Path = "file.txt" }, default);
        await Assert.That(denied.Error.Length > 0).IsTrue();
        device = device with { MayReview = true, MayAnswer = true, MayQueue = true };
        var detail = await main.HandleMobileAsync(device, new("task") { TaskId = thread.TaskId }, default);
        await Assert.That(detail.Detail is not null).IsTrue();
        await Assert.That(Convert.FromHexString(detail.Detail!.Revision).Length).IsEqualTo(System.Security.Cryptography.SHA256.HashSizeInBytes);
        var stale = await main.HandleMobileAsync(device, new("answer") { TaskId = thread.TaskId, Revision = "old", Answers = [string.Empty], Allow = true }, default);
        await Assert.That(stale.Error.Length > 0).IsTrue();
        var path = await main.HandleMobileAsync(device, new(ReadFile) { TaskId = thread.TaskId, Path = "../private.txt" }, default);
        await Assert.That(path.Error.Length > 0).IsTrue();
        var order = new MobileRequest("queue") { TaskId = thread.TaskId, OrderId = Guid.NewGuid(), Text = "Follow up later" };
        await Assert.That((await main.HandleMobileAsync(device, order, default)).Error).IsEmpty();
        await Assert.That((await main.HandleMobileAsync(device, order, default)).Error).IsEmpty();
        await Assert.That(thread.Queue.Items.Count).IsEqualTo(1);
        var answer = new MobileRequest("answer") { TaskId = thread.TaskId, Revision = detail.Detail.Revision, Answers = [string.Empty], Allow = false };
        await Assert.That((await main.HandleMobileAsync(device, answer, default)).Error).IsEmpty();
        await Assert.That((await main.HandleMobileAsync(device, answer, default)).Error.Length > 0).IsTrue();
    });

    /// <summary>Reads a changed file and its actual Git diff using the task workspace.</summary>
    /// <returns>The real node checkout test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReadsWorkspaceChanges() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        using var theme = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(
            store,
            store.Load(),
            theme,
            new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint),
            AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        repository.Write(TestRepository.FileName, "one\nmobile change\nthree\n");
        main.Projects.Open(new(Guid.NewGuid(), "Phone project", string.Empty, [new(node.Settings.Id, repository.Root)]));
        await Wait.UntilAsync(() => main.Projects.Selected.Changes.Count == 1);
        main.Composer.Prompt = "Review the checkout";
        await main.SendAsync();
        var thread = main.Selected!;
        await Wait.UntilAsync(() => !thread.IsActive);
        var device = new MobileDevice("Reviewer", "Tablet", DateTimeOffset.UnixEpoch) { MayReview = true };
        var detail = await main.HandleMobileAsync(device, new("task") { TaskId = thread.TaskId }, default);
        await Assert.That(detail.Error).IsEmpty();
        await Assert.That(detail.Detail!.Files).Contains(TestRepository.FileName);
        var read = new MobileRequest(ReadFile) { TaskId = thread.TaskId, Path = TestRepository.FileName };
        var file = await main.HandleMobileAsync(device, read, default);
        await Assert.That(file.Error).IsEmpty();
        await Assert.That(file.Text).Contains("mobile change");
        var diff = await main.HandleMobileAsync(device, read with { Action = "diff" }, default);
        await Assert.That(diff.Error).IsEmpty();
        await Assert.That(diff.Text).Contains("+mobile change");
    });
}
