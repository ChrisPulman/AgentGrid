// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Mobile;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Checks mobile requests against a real connected node and desktop conversation.</summary>
[NotInParallel]
internal sealed class MobileTaskTests
{
    /// <summary>The immediate follow-up action.</summary>
    private const string SteerAction = "steer";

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
        var blockedSteer = await main.HandleMobileAsync(device, new(SteerAction) { TaskId = thread.TaskId, OrderId = Guid.NewGuid(), Text = "Continue without approving" }, default);
        await Assert.That(blockedSteer.Error.Length > 0).IsTrue();
        await Assert.That(thread.Approvals[0].IsSent).IsFalse();
        await Assert.That(thread.Queue.Items.Count).IsEqualTo(0);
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
        var light = await main.HandleMobileAsync(device, new("task") { TaskId = thread.TaskId, SkipFiles = true }, default);
        await Assert.That(light.Detail!.Files.Length).IsEqualTo(0);
        var read = new MobileRequest(ReadFile) { TaskId = thread.TaskId, Path = TestRepository.FileName };
        var file = await main.HandleMobileAsync(device, read, default);
        await Assert.That(file.Error).IsEmpty();
        await Assert.That(file.Text).Contains("mobile change");
        var diff = await main.HandleMobileAsync(device, read with { Action = "diff" }, default);
        await Assert.That(diff.Error).IsEmpty();
        await Assert.That(diff.Text).Contains("+mobile change");
        await CheckReviewSnapshotAsync(main, thread, device);
        var followup = new MobileRequest(SteerAction) { TaskId = thread.TaskId, OrderId = Guid.NewGuid(), Text = "Review again" };
        await Assert.That((await main.HandleMobileAsync(device, followup, default)).Error.Length > 0).IsTrue();
        device = device with { MayQueue = true };
        var started = await main.HandleMobileAsync(device, followup, default);
        await Assert.That(started.Error).IsEmpty();
        await Assert.That(started.Text).IsEqualTo("Follow-up started.");
        await Assert.That(thread.Queue.Items.Count).IsEqualTo(0);
    });

    /// <summary>Mobile steering reaches the running orchestrator without changing the desktop draft or queue.</summary>
    /// <returns>The real node test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SteersRunningTask() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        await using var node = new TestNode();
        using var theme = new ThemeService(Application.Current!, ThemeChoice.Light);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, store.Load(), theme, new LocalNode(null, node.Folder, node.Settings.Id, node.Settings.Name, node.Endpoint), AvaloniaScheduler.Instance);
        await Wait.UntilAsync(() => main.Orchestrators.Count == 1);
        node.Driver.IsStuck = true;
        main.Composer.Prompt = FakeDriver.WaitPrompt;
        await main.SendAsync();
        var thread = main.Selected!;
        await Wait.UntilAsync(() => thread.Main.Phase == RunPhase.Running && !node.Driver.Requests.IsEmpty);
        node.Driver.IsStuck = false;
        main.Composer.Prompt = "Keep my local draft";
        var device = new MobileDevice("Steerer", "Phone", DateTimeOffset.UnixEpoch) { MayQueue = true };
        var reply = await main.HandleMobileAsync(device, new(SteerAction) { TaskId = thread.TaskId, OrderId = Guid.NewGuid(), Text = "Change direction now" }, default);
        await Assert.That(reply.Error).IsEmpty();
        await Assert.That(reply.Text).IsEqualTo("Steering message accepted.");
        await Assert.That(thread.Queue.Items.Count).IsEqualTo(0);
        await Assert.That(main.Composer.Prompt).IsEqualTo("Keep my local draft");
    });

    /// <summary>Replaces a pending request during a real workspace read and checks the associated approval revision.</summary>
    /// <param name="main">The connected Master.</param>
    /// <param name="thread">A conversation with a Git workspace.</param>
    /// <param name="device">The paired file reviewer.</param>
    /// <returns>The consistency checks.</returns>
    private static async Task CheckReviewSnapshotAsync(MainViewModel main, ThreadViewModel thread, MobileDevice device)
    {
        var request = new MobileRequest("task") { TaskId = thread.TaskId };
        thread.Approvals.Add(new(thread.Main, 1, new(new("Build", "First request"), [])));
        var before = await main.HandleMobileAsync(device, request with { SkipFiles = true }, default);
        var loading = main.HandleMobileAsync(device, request, default);
        thread.Approvals[0] = new(thread.Main, 1, new(new("Publish", "Replacement request"), []));
        var snapshot = (await loading).Detail!;
        var after = await main.HandleMobileAsync(device, request with { SkipFiles = true }, default);
        await Assert.That(before.Detail!.Revision).IsNotEqualTo(after.Detail!.Revision);
        await Assert.That(before.Detail.Questions[0].Text).IsNotEqualTo(after.Detail.Questions[0].Text);
        var expected = snapshot.Revision == before.Detail.Revision ? before.Detail : after.Detail;
        await Assert.That(snapshot.Revision).IsEqualTo(expected.Revision);
        await Assert.That(snapshot.Questions[0].Text).IsEqualTo(expected.Questions[0].Text);
        thread.Approvals.Clear();
    }
}
