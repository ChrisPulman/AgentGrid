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
                return Task.FromResult(mapping);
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
            await Assert.That(model.CanPreview).IsFalse();
            await Assert.That(window.FindControl<Button>("ServicesPreview")!.IsEnabled).IsFalse();
            await Pictures.SaveAsync(window, "services-empty");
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
        var forwarded = new TaskCompletionSource<PreviewMapping>(TaskCreationOptions.RunContinuationsAsynchronously);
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
        forwarded.SetResult(mapping);
        await creating;
        await Assert.That(closed).HasSingleItem();
        await Assert.That(closed[0]).IsEqualTo(mapping);
        await Assert.That(model.Active).IsEmpty();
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
        Func<WorkspaceTarget, int, int, CancellationToken, Task<PreviewMapping>>? open = null,
        Func<PreviewMapping, Task>? close = null) =>
        new(
            targets,
            active,
            list ?? (static (_, _) => Task.FromResult<int[]>([Remote])),
            open ?? (static (target, remote, local, _) => Task.FromResult(new PreviewMapping(target.HostId, target.HostName, target.Folder, remote, local))),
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
