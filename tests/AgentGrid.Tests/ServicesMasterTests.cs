// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Services.Forwarding;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Platform;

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

    /// <summary>Checks actions never switch to another node after the selected listener disappears.</summary>
    /// <returns>The rendered forward review.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RemovedSelection() => HeadlessApp.RunAsync(static async () =>
    {
        using var theme = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var target = new WorkspaceTarget(Guid.NewGuid(), Node, Folder);
        var first = new PreviewMapping(target.HostId, Node, Folder, Remote, Local);
        var second = new PreviewMapping(Guid.NewGuid(), "Second node", Folder, Remote, Local + 1);
        var active = new List<PreviewMapping> { first, second };
        var closed = new List<PreviewMapping>();
        using var model = Model(() => [target], active.ToArray, close: mapping =>
        {
            closed.Add(mapping);
            return Task.CompletedTask;
        });
        var window = new ServicesWindow(model);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Show();
        try
        {
            window.FindControl<TabControl>(Tabs)!.SelectedIndex = 1;
            window.UpdateLayout();
            var list = window.FindControl<ListBox>("ServicesActive")!;
            list.SelectedItem = second;
            await Assert.That(model.Selected).IsEqualTo(second);
            _ = active.Remove(second);
            window.OnRefresh(null, new());
            window.OnRefresh(null, new());
            await CheckDeselectedAsync(model, window);
            await model.CloseAsync();
            await Assert.That(closed).IsEmpty();
            list.SelectedItem = first;
            var copy = window.FindControl<Button>("ServicesCopy")!;
            await Assert.That(copy.Focus()).IsTrue();
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(await window.Clipboard!.TryGetTextAsync()).IsEqualTo(first.Url);
            await Pictures.SaveAsync(window, "services-copied");
            _ = active.Remove(first);
            window.OnPreview(null, new());
            await Assert.That(model.HasActive).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks local ownership, automatic discovery and real HTTP forwarding through a paired node.</summary>
    /// <returns>The rendered setup and transport checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LocalServiceSetup() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        using var profile = new TestFolder();
        using var workspace = new TestFolder();
        await using var node = new TestNode();
        await using var other = new TestNode();
        await using var local = new LocalNode(null, node.Folder, node.Settings.Id, Node, node.Endpoint);
        var here = new WorkspaceTarget(local.Id, Node, workspace.Path);
        var remote = here with { HostId = other.Settings.Id };
        await using var manager = new WorkspaceServices(profile.Path, () => [here, remote], id => id == local.Id ? local.Endpoint : other.Endpoint) { Local = local };
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var model = new ServicesViewModel(manager);
        var window = new ServicesWindow(model);
        window.Show();
        try
        {
            await Wait.UntilAsync(() => !model.Busy && model.Status.Contains("No running", StringComparison.Ordinal));
            await Assert.That(model.IsLocal).IsTrue();
            model.ServicePort = "000080";
            await Assert.That(model.CanAllow).IsFalse();
            await Assert.That(model.ServicePortError).Contains("five digits");
            model.ServicePort = "65536";
            await Assert.That(model.CanAllow).IsFalse();
            model.ServicePort = port.ToString(CultureInfo.InvariantCulture);
            await Assert.That(model.CanAllow).IsTrue();
            await Pictures.SaveAsync(window, "services-local");
            await model.SetApprovalAsync(true);
            await Assert.That(model.RemotePort).IsEqualTo(port);
            await Assert.That(manager.Active).IsEmpty();
            await Pictures.SaveAsync(window, "services-approved");
            await CheckHttpAsync(model, listener);
            await model.SetApprovalAsync(false);
            await Wait.UntilAsync(() => manager.Active.Length == 0);
            await Assert.That(model.Ports).IsEmpty();
            listener.Stop();
            await model.SetApprovalAsync(true);
            await Assert.That(model.CanRevoke).IsTrue();
            await Assert.That(model.CanOpen).IsFalse();
            await model.SetApprovalAsync(false);
            model.Target = remote;
            await Wait.UntilAsync(() => !model.Busy && model.Status.Contains("No running", StringComparison.Ordinal));
            await Assert.That(model.ServicePort).IsEmpty();
            model.ServicePort = port.ToString(CultureInfo.InvariantCulture);
            await Assert.That(model.CanAllow).IsFalse();
            await Assert.That(() => manager.SetApproval(remote, port, true)).Throws<IOException>();
            await Pictures.SaveAsync(window, "services-remote");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A cancelled service lookup leaves the saved owner decision in effect.</summary>
    /// <returns>The interrupted refresh and grant checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CancelAfterApproval() => HeadlessApp.RunAsync(static async () =>
    {
        using var profile = new TestFolder();
        using var workspace = new TestFolder();
        await using var node = new TestNode();
        using var pending = new TcpListener(IPAddress.Loopback, 0);
        pending.Start();
        var endpoint = node.Endpoint with { Port = ((IPEndPoint)pending.LocalEndpoint).Port };
        await using var local = new LocalNode(null, node.Folder, node.Settings.Id, Node, endpoint);
        var target = new WorkspaceTarget(local.Id, Node, workspace.Path);
        await using var manager = new WorkspaceServices(profile.Path, () => [target], _ => endpoint) { Local = local };
        using var model = new ServicesViewModel(manager);
        model.Refresh();
        model.ServicePort = Remote.ToString(CultureInfo.InvariantCulture);
        var grant = model.SetApprovalAsync(true);
        model.Cancel();
        await grant;
        await Assert.That(model.Status).Contains($"Port {Remote} approved.");
        await Assert.That(model.Status).Contains("refresh cancelled");
        await Assert.That(model.CanRevoke).IsTrue();
        var revoke = model.SetApprovalAsync(false);
        model.Cancel();
        await revoke;
        await Assert.That(model.Status).Contains($"Approval removed for port {Remote}.");
        await Assert.That(model.CanAllow).IsTrue();
    });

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
            await CheckDeselectedAsync(model, window);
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

    /// <summary>Checks a browser request and response through a real forward.</summary>
    /// <param name="model">Service editor.</param>
    /// <param name="listener">Loopback HTTP server.</param>
    /// <returns>The exchange through the forwarded port.</returns>
    private static async Task CheckHttpAsync(ServicesViewModel model, TcpListener listener)
    {
        const int seconds = 15;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var token = timeout.Token;
        var mapping = await model.OpenAsync();
        await Assert.That(mapping).IsNotNull();
        using var browser = new TcpClient();
        await browser.ConnectAsync(IPAddress.Loopback, mapping!.LocalPort, token);
        await using var request = browser.GetStream();
        await request.WriteAsync("GET / HTTP/1.0\r\n\r\n"u8.ToArray(), token);
        using var client = await listener.AcceptTcpClientAsync(token);
        await using var stream = client.GetStream();
        using var reader = new StreamReader(stream);
        await Assert.That(await reader.ReadLineAsync(token)).IsEqualTo("GET / HTTP/1.0");
        await Assert.That(await reader.ReadLineAsync(token)).IsEqualTo(string.Empty);
        await stream.WriteAsync("HTTP/1.0 200 OK\r\n\r\nready\r\n"u8.ToArray(), token);
        using var response = new StreamReader(request);
        await Assert.That(await response.ReadLineAsync(token)).IsEqualTo("HTTP/1.0 200 OK");
        await Assert.That(await response.ReadLineAsync(token)).IsEqualTo(string.Empty);
        await Assert.That(await response.ReadLineAsync(token)).IsEqualTo("ready");
    }

    /// <summary>Verifies a removed listener does not redirect any action.</summary>
    /// <param name="model">Workspace forwards.</param>
    /// <param name="window">Active service list.</param>
    /// <returns>The selection and control checks.</returns>
    private static async Task CheckDeselectedAsync(ServicesViewModel model, ServicesWindow window)
    {
        await Assert.That(model.Selected).IsNull();
        await Assert.That(model.CanPreview).IsFalse();
        await Assert.That(model.CanClose).IsFalse();
        await Assert.That(window.FindControl<Button>("ServicesCopy")!.IsEnabled).IsFalse();
    }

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
        var input = window.FindControl<TextBox>("ServicesLocalPort")!;
        _ = input.Focus();
        input.SelectAll();
        window.KeyTextInput("123456");
        await Assert.That(model.LocalPort).IsEqualTo("123456");
        await Assert.That(model.CanOpen).IsFalse();
        await Assert.That(window.LocalPortMessage.Text).Contains("65535");
        await Assert.That(AutomationProperties.GetHelpText(input)).IsEqualTo(model.LocalPortError);
        await Assert.That(AutomationProperties.GetLiveSetting(window.ServicesStatus)).IsEqualTo(AutomationLiveSetting.Polite);
        await Pictures.SaveAsync(window, "services-invalid");
        model.LocalPort = "-1";
        await Assert.That(model.CanOpen).IsFalse();
        model.LocalPort = "70000";
        await Assert.That(model.CanOpen).IsFalse();
        model.LocalPort = "0";
        await Assert.That(model.CanOpen).IsTrue();
        await Pictures.SaveAsync(window, "services-ready");
    }
}
