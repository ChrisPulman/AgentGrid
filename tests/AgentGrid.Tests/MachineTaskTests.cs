// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Machines;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;
using Avalonia;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.Tests;

/// <summary>Verifies the temporary TLS host, real native repository and Master task lifecycle.</summary>
internal sealed class MachineTaskTests
{
    /// <summary>Ensures the checkout is confirmed before revealing any task prompt.</summary>
    /// <returns>The authenticated integration test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task IsolatedCheckout() => HeadlessApp.RunAsync(static async () =>
    {
        using var folder = new TestFolder();
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var store = new MasterStore(folder.Path);
        await using var main = new MainViewModel(store, store.Load(), themes, null, AvaloniaScheduler.Instance);
        var endpoint = node.Endpoint;
        var paired = new SavedHost(node.Settings.Id, node.Settings.Name, endpoint.Hosts[0], endpoint.Port, endpoint.Fingerprint, endpoint.Token);
        var state = (await repository.RunAsync(ProjectAction.Read)).State!;
        var spec = new MachineSpec("fixture", "small-linux", "standard", "local", 1, 1, state.Remote, state.HeadCommit, $"Agent of {node.Settings.Name}", "Inspect the selected repository");
        var target = new MachineTarget("fixture", state.Root);
        var quote = new MachineQuote(Guid.NewGuid(), spec, 1, TimeProvider.System.GetUtcNow().AddMinutes(1), "Test fixture");
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var wrong = quote with { Spec = spec with { Revision = "wrong-revision" } };
        await Assert.That(async () => await main.RunMachineAsync(wrong, target, paired, deadline.Token)).Throws<IOException>();
        await Assert.That(node.Driver.Requests).IsEmpty();
        await Assert.That(main.FindHost(paired.Id)).IsNull();
        node.Driver.Answers.Enqueue("Inspection finished");
        await main.RunMachineAsync(quote, target, paired, deadline.Token);
        await Assert.That(main.Threads).HasSingleItem();
        var thread = main.Threads[0];
        await Assert.That(thread.Main.Phase).IsEqualTo(RunPhase.Completed);
        await Assert.That(thread.TaskId).IsEqualTo(quote.Id);
        await Assert.That(thread.Project!.FindFolder(paired.Id)).IsEqualTo(state.Root);
        await Assert.That(node.Driver.Requests).HasSingleItem();
        await Assert.That(node.Driver.Requests.ToArray()[0].Permission).IsEqualTo(PermissionLevel.Supervised);
        await Assert.That(main.FindHost(paired.Id)).IsNull();
        await Assert.That(main.Hosts).IsEmpty();
        await Assert.That(store.Load().Hosts).IsEmpty();
    });
}
