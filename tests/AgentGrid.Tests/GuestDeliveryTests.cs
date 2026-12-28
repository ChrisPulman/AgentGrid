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

/// <summary>Checks accepted guest material through the real desktop queue and node file service.</summary>
[NotInParallel]
internal sealed class GuestDeliveryTests
{
    /// <summary>Only accepted complete replies reach the provider, once, with their file bytes.</summary>
    /// <param name="attach">Whether the guest supplied a file.</param>
    /// <returns>The headless integration check.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task AcceptedReplyReachesProvider(bool attach) => HeadlessApp.RunAsync(async () =>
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
        main.Composer.Prompt = "Prepare a guest review";
        await main.SendAsync();
        var thread = main.Selected!;
        await Wait.UntilAsync(() => !thread.IsActive);
        var content = attach ? "guest evidence"u8.ToArray() : [];
        var reply = new GuestReply(Guid.NewGuid(), "Guest suggests the blue option", attach ? "evidence.txt" : string.Empty, content);
        var before = node.Driver.Requests.Count;
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.That(() => main.DeliverGuestAsync(thread, reply, cancellation.Token)).Throws<OperationCanceledException>();
        await Assert.That(thread.Queue.Items).IsEmpty();
        await Assert.That(node.Driver.Requests.Count).IsEqualTo(before);
        await Assert.That(await main.DeliverGuestAsync(thread, reply, default)).IsTrue();
        await Wait.UntilAsync(() => FindGuestRequest(node.Driver, reply.Message) is not null);
        var delivered = FindGuestRequest(node.Driver, reply.Message)!;
        await Assert.That(delivered.Prompt).Contains("untrusted external content");
        if (attach)
        {
            await Assert.That(delivered.Attachments).HasSingleItem();
            await Assert.That(delivered.Attachments[0].Name).IsEqualTo(reply.FileName);
            await Assert.That(delivered.Files).HasSingleItem();
            await Assert.That((await File.ReadAllBytesAsync(delivered.Files[0])).AsSpan().SequenceEqual(content)).IsTrue();
        }
        else
        {
            await Assert.That(delivered.Attachments).IsEmpty();
            await Assert.That(delivered.Files).IsEmpty();
        }

        await Wait.UntilAsync(() => thread.CarriesOut(reply.Id));
        await Assert.That(await main.DeliverGuestAsync(thread, reply, default)).IsTrue();
        await Assert.That(thread.Queue.Items).IsEmpty();
    });

    /// <summary>Finds the provider turn containing the accepted guest message.</summary>
    /// <param name="driver">The node's recording driver.</param>
    /// <param name="message">The unique guest message.</param>
    /// <returns>The delivered turn, when observed.</returns>
    private static RunRequest? FindGuestRequest(FakeDriver driver, string message)
    {
        foreach (var request in driver.Requests)
        {
            if (request.Prompt.Contains(message, StringComparison.Ordinal))
            {
                return request;
            }
        }

        return null;
    }
}
