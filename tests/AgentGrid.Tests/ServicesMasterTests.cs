// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Forwarding;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;

namespace AgentGrid.Tests;

/// <summary>Exercises reviewed workspace targets, stale requests and explicit loopback forwarding.</summary>
internal sealed class ServicesMasterTests
{
    /// <summary>The port shared by the isolated remote services.</summary>
    private const int Remote = 3_000;

    /// <summary>First available local port.</summary>
    private const int Local = 45_031;

    /// <summary>The active-forward tab selector.</summary>
    private const string Tabs = "ServicesTabs";

    /// <summary>The remote workspace used by the fixture.</summary>
    private const string Folder = "/home/dev/project";

    /// <summary>The first connected node.</summary>
    private const string Node = "Build node";

    /// <summary>Discovery never opens a port and explicit mappings remain isolated across targets.</summary>
    /// <returns>The Master window checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewedForwards() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var first = new WorkspaceTarget(Guid.NewGuid(), Node, Folder);
        var second = new WorkspaceTarget(Guid.NewGuid(), "Test node", Folder);
        var active = new List<PreviewMapping>();
        var opened = new List<WorkspaceTarget>();
        using var model = Model(
            () => [first, second],
            active.ToArray,
            open: (target, remote, local, _) =>
            {
                opened.Add(target);
                var mapping = new PreviewMapping(target.HostId, target.HostName, target.Folder, remote, Local + active.Count);
                active.Add(mapping);
                return Task.FromResult((mapping, true));
            },
            close: mapping =>
            {
                _ = active.Remove(mapping);
                return Task.CompletedTask;
            });
        var window = new ServicesWindow(model);
        window.Show();
        try
        {
            await Assert.That(model.Target).IsEqualTo(first);
            await Assert.That(model.CanOpen).IsFalse();
            await model.ListAsync();
            await Assert.That(opened).IsEmpty();
            await Assert.That(model.RemotePort).IsEqualTo(Remote);
            await CheckPortsAsync(model, window);
            window.OnOpen(null, new());
            await Wait.UntilAsync(() => window.FindControl<TabControl>(Tabs)!.SelectedIndex == 1);
            await Assert.That(opened).HasSingleItem();
            await Assert.That(model.PreviewUri!.Port).IsEqualTo(Local);
            model.Target = second;
            await Assert.That(model.Ports).IsEmpty();
            await model.ListAsync();
            await model.OpenAsync();
            await Assert.That(active.Count).IsEqualTo(1 + 1);
            await Assert.That(active[0].RemotePort).IsEqualTo(active[1].RemotePort);
            await Assert.That(active[0].HostId).IsNotEqualTo(active[1].HostId);
            await Assert.That(active[0].LocalPort).IsNotEqualTo(active[1].LocalPort);
            await Pictures.SaveAsync(window, "services-active");
            await model.CloseAsync();
            await Assert.That(active).HasSingleItem();
            active.Clear();
            model.Refresh();
            await CheckEmptyAsync(model, window);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A delayed result never attaches a service to a different workspace or a closed editor.</summary>
    /// <returns>The stale-operation checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LateResults() => HeadlessApp.RunAsync(static async () =>
    {
        var first = new WorkspaceTarget(Guid.NewGuid(), Node, Folder);
        var second = first with { Folder = "/home/dev/other" };
        var listed = new TaskCompletionSource<int[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var forwarded = new TaskCompletionSource<(PreviewMapping Mapping, bool Created)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new List<PreviewMapping>();
        var calls = 0;
        var model = Model(
            () => [first, second],
            static () => [],
            list: (_, _) =>
            {
                calls++;
                return calls == 1 ? listed.Task : Task.FromResult<int[]>([Remote]);
            },
            open: (_, _, _, _) => forwarded.Task,
            close: mapping =>
            {
                closed.Add(mapping);
                return Task.CompletedTask;
            });
        model.Refresh();
        var pending = model.ListAsync();
        model.Target = second;
        listed.SetResult([Remote]);
        await pending;
        await Assert.That(model.Ports).IsEmpty();
        await Assert.That(model.Status).Contains("Refresh");
        await model.ListAsync();
        var creating = model.OpenAsync();
        model.Dispose();
        var mapping = new PreviewMapping(second.HostId, second.HostName, second.Folder, Remote, Local);
        forwarded.SetResult((mapping, true));
        await creating;
        await Assert.That(closed).HasSingleItem();
        await Assert.That(closed[0]).IsEqualTo(mapping);
        await Assert.That(model.Active).IsEmpty();
    });

    /// <summary>A failed request must not navigate to another workspace's existing preview.</summary>
    /// <returns>The service selection check.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FailedForwardStaysOnSetup() => HeadlessApp.RunAsync(static async () =>
    {
        var target = new WorkspaceTarget(Guid.NewGuid(), Node, Folder);
        var existing = new PreviewMapping(Guid.NewGuid(), "Other node", Folder, Remote, Local);
        using var model = Model(
            () => [target],
            () => [existing],
            open: static (_, _, _, _) => throw new IOException("Port occupied."));
        var window = new ServicesWindow(model);
        window.Show();
        try
        {
            await model.ListAsync();
            window.OnOpen(null, new());
            await Assert.That(model.Status).Contains("Port occupied");
            await Assert.That(window.FindControl<TabControl>(Tabs)!.SelectedIndex).IsEqualTo(0);
            await Assert.That(model.Selected).IsEqualTo(existing);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Cancellation closes only a new forward, never a listener reused by the node.</summary>
    /// <param name="reuse">Whether the listener was already active.</param>
    /// <returns>The cancelled request check.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LateForwardAfterCancellation(bool reuse) => HeadlessApp.RunAsync(async () =>
    {
        var target = new WorkspaceTarget(Guid.NewGuid(), Node, Folder);
        var mapping = new PreviewMapping(target.HostId, Node, Folder, Remote, Local);
        var closed = new List<PreviewMapping>();
        var result = new TaskCompletionSource<(PreviewMapping Mapping, bool Created)>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = Model(
            () => [target],
            () => reuse ? [mapping] : [],
            open: (_, _, _, _) => result.Task,
            close: item =>
            {
                closed.Add(item);
                return Task.CompletedTask;
            });
        model.Refresh();
        await model.ListAsync();
        var opening = model.OpenAsync();
        model.Cancel();
        result.SetResult((mapping, !reuse));
        await opening;
        await Assert.That(model.Status).Contains("Cancelled");
        await Assert.That(closed.Count).IsEqualTo(reuse ? 0 : 1);
        await Assert.That(model.CanPreview).IsEqualTo(reuse);
    });

    /// <summary>Collision and cancellation restore usable controls without reporting a ready preview.</summary>
    /// <returns>The recovery checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task FailureAndCancellation() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var target = new WorkspaceTarget(Guid.NewGuid(), Node, Folder);
        var wait = false;
        using var model = Model(
            () => [target],
            static () => [],
            list: async (_, token) =>
            {
                if (wait)
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }

                return [Remote];
            },
            open: static (_, _, _, _) => throw new IOException("The requested local port is already in use."));
        var window = new ServicesWindow(model);
        window.Show();
        try
        {
            await model.ListAsync();
            await model.OpenAsync();
            await Assert.That(model.Status).Contains("already in use");
            await Assert.That(model.CanOpen).IsTrue();
            await Assert.That(model.CanPreview).IsFalse();
            await Pictures.SaveAsync(window, "services-error");
            wait = true;
            var pending = model.ListAsync();
            await Assert.That(model.Busy).IsTrue();
            model.Cancel();
            await pending;
            await Assert.That(model.Busy).IsFalse();
            await Assert.That(model.CanList).IsTrue();
            await Assert.That(model.Status).Contains("Cancelled");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks recovery from an empty list without opening a service.</summary>
    /// <param name="model">Service state.</param>
    /// <param name="window">Open service editor.</param>
    /// <returns>The navigation checks.</returns>
    private static async Task CheckEmptyAsync(ServicesViewModel model, ServicesWindow window)
    {
        await Assert.That(model.CanPreview).IsFalse();
        await Assert.That(window.FindControl<Button>("ServicesPreview")!.IsEnabled).IsFalse();
        await Pictures.SaveAsync(window, "services-empty");
        await Assert.That(window.FindControl<Button>("BrowseServices")!.IsEffectivelyVisible).IsTrue();
        window.OnAvailable(null, new());
        await Assert.That(window.FindControl<TabControl>(Tabs)!.SelectedIndex).IsEqualTo(0);
        await Assert.That(model.Active).IsEmpty();
    }

    /// <summary>Constructs an editor with isolated deterministic operations.</summary>
    /// <param name="targets">Workspace choices.</param>
    /// <param name="active">Active mappings.</param>
    /// <param name="list">Optional discovery operation.</param>
    /// <param name="open">Optional forward operation.</param>
    /// <param name="close">Optional shutdown operation.</param>
    /// <returns>The editor.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ServicesViewModel Model(
        Func<WorkspaceTarget[]> targets,
        Func<PreviewMapping[]> active,
        Func<WorkspaceTarget, CancellationToken, Task<int[]>>? list = null,
        Func<WorkspaceTarget, int, int, CancellationToken, Task<(PreviewMapping Mapping, bool Created)>>? open = null,
        Func<PreviewMapping, Task>? close = null) =>
        new(
            targets,
            active,
            list ?? (static (_, _) => Task.FromResult<int[]>([Remote])),
            open ?? (static (target, remote, local, _) => Task.FromResult((new PreviewMapping(target.HostId, target.HostName, target.Folder, remote, local), true))),
            close ?? (static _ => Task.CompletedTask));

    /// <summary>Validates the editable local port.</summary>
    /// <param name="model">Service selection.</param>
    /// <param name="window">Rendered dialog.</param>
    /// <returns>The rendered checks.</returns>
    private static async Task CheckPortsAsync(ServicesViewModel model, ServicesWindow window)
    {
        await Assert.That(window.FindControl<ComboBox>("ServicesTarget")!.SelectedIndex).IsEqualTo(0);
        await Assert.That(window.FindControl<ComboBox>("ServicesPort")!.SelectedIndex).IsEqualTo(0);
        model.LocalPort = "-1";
        await Assert.That(model.CanOpen).IsFalse();
        model.LocalPort = "70000";
        await Assert.That(model.CanOpen).IsFalse();
        model.LocalPort = "0";
        await Assert.That(model.CanOpen).IsTrue();
        await Pictures.SaveAsync(window, "services-ready");
    }
}
