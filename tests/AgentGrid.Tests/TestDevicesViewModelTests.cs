// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.TestDevices;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Exercises local device review and explicitly approved worker actions.</summary>
[NotInParallel]
internal sealed class TestDevicesViewModelTests
{
    /// <summary>Portrait request.</summary>
    private const string Portrait = "portrait";

    /// <summary>Landscape request.</summary>
    private const string Landscape = "landscape";

    /// <summary>Physical device fixture name.</summary>
    private const string Phone = "Phone";

    /// <summary>Fixture tool status.</summary>
    private const string Notice = "Tools ready.";

    /// <summary>Image request.</summary>
    private const string FrameCommand = "frame";

    /// <summary>The selected paired worker.</summary>
    private const string Node = "Local";

    /// <summary>A second inventory host.</summary>
    private const string Other = "Other";

    /// <summary>The discovered fixture identifier.</summary>
    private const string Id = "android:test-device";

    /// <summary>Android fixture name.</summary>
    private const string AndroidName = "Pixel";

    /// <summary>One permitted gesture.</summary>
    private const string Gesture = "tap 1 1";

    /// <summary>Refresh discards stale devices and requires a new choice after re-pairing.</summary>
    /// <returns>The host refresh assertions.</returns>
    [Test]
    internal async Task RefreshHosts()
    {
        await using var node = new TestNode();
        var endpoint = node.Endpoint;
        await using var model = new TestDevicesViewModel([], static (_, _) => { })
        {
            ReadHosts = () => new() { [Node] = endpoint },
            Discover = static (_, _) => Task.FromResult<(DeviceTarget[], string)>(([new(Id, AndroidName)], Notice)),
        };
        model.RefreshHosts();
        await Assert.That(model.Hosts).Contains(Node);
        model.Host = Node;
        await model.DiscoverAsync();
        await Assert.That(model.CanConnect).IsTrue();
        model.RefreshHosts();
        await Assert.That(model.Host).IsEqualTo(Node);
        await Assert.That(model.CanConnect).IsFalse();
        endpoint = endpoint with { Fingerprint = "changed" };
        model.RefreshHosts();
        await Assert.That(model.Host).IsNull();
        await Assert.That(model.CanDiscover).IsFalse();
    }

    /// <summary>Shows installed profiles when the local service is offline without connecting.</summary>
    /// <returns>The inventory assertions.</returns>
    [Test]
    internal async Task OfflineLocalInventory()
    {
        await using var model = new TestDevicesViewModel([], static (_, _) => { }) { ReadInstalled = static _ => Task.FromResult<string[]>(["Android · Offline"]) };
        await model.DiscoverAsync();
        await Assert.That(model.Installed).Contains("Offline");
        await Assert.That(model.IsLocalHost).IsFalse();
        await Assert.That(model.CanConnect).IsFalse();
        await Assert.That(model.CanDiscover).IsTrue();
    }

    /// <summary>Installed profiles are visible before permission and cannot be used as live targets.</summary>
    /// <returns>The discovery and permission checks.</returns>
    [Test]
    internal async Task LocalProfilesAndAccess()
    {
        await using var node = new TestNode();
        await using var local = new LocalNode(null, node.Folder, node.Settings.Id, Node, node.Endpoint);
        const string profile = "Android · Pixel";
        var reads = 0;
        await using var model = new TestDevicesViewModel(new() { [Node] = node.Endpoint, [Other] = node.Endpoint with { Token = "remote" } }, static (_, _) => { })
        {
            Local = local,
            Host = Node,
            ReadInstalled = static _ => Task.FromResult<string[]>([profile]),
            Discover = (_, _) =>
            {
                reads++;
                return Task.FromResult<(DeviceTarget[], string)>(([new(Id, AndroidName)], Notice));
            },
        };
        await model.DiscoverAsync();
        await Assert.That(model.Installed).IsEqualTo(profile);
        await Assert.That(model.LocalAllowed).IsFalse();
        await Assert.That(model.CanConnect).IsFalse();
        await Assert.That(reads).IsZero();
        await model.SetLocalAccessAsync(true);
        await Assert.That(model.LocalAllowed).IsTrue();
        await Assert.That(model.CanConnect).IsTrue();
        await Assert.That(reads).IsEqualTo(1);
        await model.SetLocalAccessAsync(false);
        await Assert.That(model.CanConnect).IsFalse();
        await Assert.That(model.Targets).IsEmpty();
        model.Host = Other;
        await Assert.That(model.ShowLocal).IsFalse();
        await model.SetLocalAccessAsync(true);
        await Assert.That(DeviceGrants.Allows(node.Folder, Secrets.Hash(node.Endpoint.Token))).IsFalse();
    }

    /// <summary>Recommendations are bounded by fresh inventory and never grant access.</summary>
    /// <returns>The selection and task context checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SuggestDevice() => HeadlessApp.RunAsync(static async () =>
    {
        const string simulator = "ios:sample-udid";
        await using var node = new TestNode();
        var answer = "9";
        var sent = string.Empty;
        var request = string.Empty;
        var model = new TestDevicesViewModel(new() { [Node] = node.Endpoint }, static (_, _) => { })
        {
            Host = Node,
            TaskName = "Check the layout on iOS",
            Previous = (Node, Id),
            Discover = static (_, _) => Task.FromResult<(DeviceTarget[], string)>(([new(Id, AndroidName), new(simulator, "iPhone")], Notice)),
            Recommend = (text, _) =>
            {
                request = text;
                return Task.FromResult(answer);
            },
            Open = static (_, id, _) => Task.FromResult<IDeviceConnection>(id == simulator ? new DeviceConnection() : throw new InvalidOperationException()),
            ApplyDevice = (host, id) =>
            {
                sent = id;
                return Task.FromResult(host == Node);
            },
        };
        const int width = 500;
        const int height = 580;
        var window = new TestDevicesWindow(model) { Width = width, Height = height };
        window.Show();
        try
        {
            await Assert.That(model.CanDiscover).IsTrue();
            await Assert.That(model.CanConnect).IsFalse();
            await model.DiscoverAsync();
            await Assert.That(model.CanConnect).IsTrue();
            await Assert.That(model.Android).IsTrue();
            await model.RecommendAsync();
            await Assert.That(model.Android).IsTrue();
            await Assert.That(request).DoesNotContain(simulator);
            answer = "2";
            await model.RecommendAsync();
            await Assert.That(model.Target).IsEqualTo(model.Targets[1]);
            await Assert.That(model.Connected).IsFalse();
            await Pictures.SaveAsync(window, "task-device-choice");
            await model.ConnectAsync();
            await Wait.UntilAsync(() => model.Ready);
            await Assert.That(sent).IsEmpty();
            await model.UseForTaskAsync();
            await Assert.That(sent).IsEqualTo(simulator);
            await Assert.That(model.Granted).IsFalse();
            await Assert.That(model.CanRecommend).IsFalse();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Checks the smallest supported approval view with a real pending worker exchange.</summary>
    /// <returns>The local owner review and denial.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task CompactOwnerReview() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        var connection = new DeviceConnection();
        var model = Create(connection, node.Endpoint, static (_, _) => { });
        var window = new TestDevicesWindow(model);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Show();
        try
        {
            await GrantAsync(model);
            using var timeout = new CancellationTokenSource(Wait.Patience);
            var request = CallAsync(model, FrameCommand, timeout.Token);
            await Wait.UntilAsync(() => model.Pending || request.IsCompleted);
            await Assert.That(model.Pending).IsTrue();
            window.UpdateLayout();
            await Pictures.SaveAsync(window, "device-compact-approval");
            await Assert.That(window.Approval.IsEffectivelyVisible).IsTrue();
            window.KeyPress(Key.F6, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.F6, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(model.Pending).IsTrue();
            await Assert.That(window.FocusManager?.GetFocusedElement() is Button { Content: "Deny" }).IsTrue();
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(await request).DoesNotContain("OK");
            await Assert.That(connection.Actions).IsEmpty();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Distinguishes a lost device response from an owner denial.</summary>
    /// <returns>The worker response after a single approved attempt.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ApprovedFailure() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        var connection = new DeviceConnection { FailInput = true };
        await using var model = Create(connection, node.Endpoint, static (_, _) => { });
        await GrantAsync(model);
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var request = CallAsync(model, Gesture, timeout.Token);
        await Wait.UntilAsync(() => model.Pending || request.IsCompleted);
        await Assert.That(model.Pending).IsTrue();
        model.Decide(true);
        var reply = await request;
        await Assert.That(reply).StartsWith("ERROR");
        await Assert.That(reply).Contains("Check the device before retrying");
        await Assert.That(reply).DoesNotContain("private");
        await Assert.That(connection.Actions).HasSingleItem();
        await Assert.That(model.Pending).IsFalse();
    });

    /// <summary>Draft selections exclude physical phones and never reserve the device.</summary>
    /// <returns>The selection review.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SelectDraftEmulator() => HeadlessApp.RunAsync(static async () =>
    {
        const string emulator = "android:emulator-5586";
        const int width = 730;
        const int height = 620;
        await using var node = new TestNode();
        var choice = string.Empty;
        var model = new TestDevicesViewModel(new() { [Node] = node.Endpoint }, static (_, _) => { })
        {
            Host = Node,
            Discover = static (_, _) => Task.FromResult<(DeviceTarget[], string)>(([new(Id, Phone), new(emulator, "Pixel 7")], Notice)),
            ChooseDraft = (host, target) =>
            {
                choice = target;
                return host == Node;
            },
        };
        var window = new TestDevicesWindow(model) { Width = width, Height = height };
        window.Show();
        try
        {
            await model.DiscoverAsync();
            model.Target = model.Targets[0];
            await Assert.That(model.PickDraft(false)).IsFalse();
            await Assert.That(model.PickDraft(true)).IsTrue();
            await Assert.That(choice).IsEqualTo("auto");
            await model.DiscoverAsync();
            model.Target = model.Targets[1];
            await Assert.That(model.PickDraft(false)).IsTrue();
            await Assert.That(choice).IsEqualTo(emulator);
            await Assert.That(model.Connected).IsFalse();
            await Assert.That(model.Granted).IsFalse();
            await Pictures.SaveAsync(window, "task-device-draft");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>The paired device relay publishes only to the approved task's next provider turn.</summary>
    /// <returns>The real relay handshake and status checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task GrantForOneTask() => HeadlessApp.RunAsync(static async () =>
    {
        const string serial = "android:emulator-5578";
        await using var node = new TestNode();
        DeviceGrants.Set(node.Folder, string.Empty, true);
        var host = Guid.NewGuid();
        var task = Guid.NewGuid();
        var current = true;
        await using var model = new TestDevicesViewModel(new() { [Node] = node.Endpoint }, static (_, _) => { })
        {
            GrantTaskId = task,
            GrantHostId = _ => host,
            GrantCurrent = () => current,
            ApplyDevice = static (_, _) => Task.FromResult(true),
            Discover = static (_, _) => Task.FromResult<(DeviceTarget[], string)>(([new(serial, "Pixel")], Notice)),
            Open = static (_, _, _) => Task.FromResult<IDeviceConnection>(new DeviceConnection()),
        };
        await GrantAsync(model);
        var empty = string.Empty;
        var request = new RunRequest(Guid.NewGuid(), "provider", Node, empty, empty, PermissionLevel.ReadOnly, empty, empty, empty, empty, task, 0) { Device = new(host, serial) };
        var owner = Secrets.Hash(node.Endpoint.Token);
        var environment = TaskDeviceRelay.Environment(request, host, false, node.Folder, owner);
        await Assert.That(environment.ContainsKey(TaskDeviceRelay.Variable)).IsTrue();
        var values = environment[TaskDeviceRelay.Variable].Split('.');
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var reply = await BrowserPipe.CallAsync(values[0], values[1], "device.status", timeout.Token);
        await Assert.That(reply).Contains(serial);
        current = false;
        await Assert.That(await CallAsync(model, "status", timeout.Token)).Contains("denied");
        DeviceGrants.Set(node.Folder, string.Empty, false);
        await Assert.That(TaskDeviceRelay.Environment(request, host, false, node.Folder, owner).Count).IsEqualTo(0);
        model.Stop();
    });

    /// <summary>Inventory belongs to one host and selection freezes during discovery.</summary>
    /// <returns>The inventory review.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task InventoryResetsWithHostAndLocksWhileBusy() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        var inventory = new TaskCompletionSource<(DeviceTarget[] Targets, string Notice)>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var model = new TestDevicesViewModel(new() { [Node] = node.Endpoint, [Other] = node.Endpoint }, static (_, _) => { })
        { Discover = (_, token) => inventory.Task.WaitAsync(token) };
        model.Host = Node;
        var discovery = model.DiscoverAsync();
        await Assert.That(model.Busy).IsTrue();
        await Assert.That(model.Locked).IsTrue();
        model.Host = Other;
        model.Target = "Unreviewed";
        await Assert.That(model.Host).IsEqualTo(Node);
        await Assert.That(model.Target).IsNull();
        inventory.SetResult(([new(Id, Phone)], Notice));
        await discovery.WaitAsync(Wait.Patience);
        await Assert.That(model.Targets.Length).IsEqualTo(1);
        await Assert.That(model.Status).Contains(Notice);
        model.Target = model.Targets[0];
        model.Host = Other;
        await Assert.That(model.Targets).IsEmpty();
        await Assert.That(model.Target).IsNull();
        await Assert.That(model.Locked).IsFalse();
    });

    /// <summary>A device accepting rotation while returning unchanged frames explains the lock and resets on disconnect.</summary>
    /// <returns>The device notice and cleanup checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RotationNoticeFollowsLiveFrames() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        var connection = new DeviceConnection();
        await using var model = Create(connection, node.Endpoint, static (_, _) => { });
        await ConnectAsync(model);
        await model.InputAsync(Landscape);
        await Assert.That(model.RotationNotice).IsEmpty();
        await Wait.UntilAsync(() => model.RotationNotice.Length > 0);
        await Assert.That(model.RotationNotice).Contains("lock rotation");
        await Assert.That(connection.Actions).IsEquivalentTo([Landscape]);
        await model.InputAsync(Portrait);
        await Assert.That(model.RotationNotice).IsEmpty();
        await Wait.UntilAsync(() => model.RotationNotice.Length > 0);
        await model.DisconnectAsync();
        await Assert.That(model.RotationNotice).IsEmpty();
    });

    /// <summary>Exercises a specifically selected disposable Android emulator through a paired node.</summary>
    /// <returns>Rotation, control and screenshot checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LiveAndroidWorkspace() => HeadlessApp.RunAsync(static async () =>
    {
        var serial = Environment.GetEnvironmentVariable("AGENTGRID_ROTATION_EMULATOR");
        if (serial is null || !serial.StartsWith("emulator-", StringComparison.Ordinal))
        {
            Skip.Test("Requires an explicitly selected disposable emulator.");
            return;
        }

        await using var node = new TestNode();
        DeviceGrants.Set(node.Folder, string.Empty, true);
        var model = new TestDevicesViewModel(new() { [Node] = node.Endpoint }, static (_, _) => { })
        {
            GrantTaskId = Guid.NewGuid(),
            GrantHostId = _ => node.Settings.Id,
            GrantCurrent = static () => true,
            ApplyDevice = static (_, _) => Task.FromResult(true),
            Constraint = new(node.Settings.Id, $"android:{serial}"),
            Host = Node,
        };
        var window = new TestDevicesWindow(model);
        window.Show();
        try
        {
            await model.DiscoverAsync();
            model.Target = Array.Find(model.Targets, target => target.EndsWith($"android:{serial}", StringComparison.Ordinal));
            await Assert.That(model.Android).IsTrue();
            await model.ConnectAsync();
            await Wait.UntilAsync(() => model.Ready || !model.Connected);
            await Assert.That(model.Ready).IsTrue().Because(model.Status);
            await CheckLiveGrantAsync(node, model);
            await model.InputAsync(Portrait);
            await Wait.UntilAsync(() => model.Frame is { } frame && frame.PixelSize.Height > frame.PixelSize.Width);
            await Pictures.SaveAsync(window, "android-portrait");
            var viewport = window.FindControl<Border>("Viewport")!;
            await Assert.That(viewport.Bounds.Height).IsEqualTo(window.ClientSize.Height);
            await model.InputAsync(Landscape);
            await Wait.UntilAsync(() => model.Frame is { } frame && frame.PixelSize.Width > frame.PixelSize.Height);
            var rotated = model.Frame;
            await Wait.UntilAsync(() => model.Ready && model.Frame != rotated);
            await Assert.That(model.RotationNotice).IsEmpty();
            await Pictures.SaveAsync(window, "android-landscape");
            await Assert.That(viewport.Bounds.Width).IsEqualTo(window.ClientSize.Width);
            await CheckCompactSettingsAsync(window, viewport);
            await model.InputAsync("recents");
            await model.InputAsync("back");
            await model.InputAsync("home");
            await CheckLauncherAsync(model, window);
            await Assert.That(model.Connected).IsTrue();
        }
        finally
        {
            await model.DisconnectAsync();
            window.Close();
            DeviceGrants.Set(node.Folder, string.Empty, false);
        }
    });

    /// <summary>Checks the edge choice and coordinate transform at both rotations.</summary>
    /// <param name="wide">Whether the live frame is landscape.</param>
    /// <returns>The calculated frame checks.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task FitsLivePixels(bool wide)
    {
        const int shortEdge = 1080;
        const int longEdge = 2400;
        const int rail = 44;
        const int width = 1000;
        const int height = 800;
        var pixels = wide ? new PixelSize(longEdge, shortEdge) : new PixelSize(shortEdge, longEdge);
        var bounds = new Size(width, height);
        await Assert.That(TestDevicesWindow.UseSideRail(bounds, pixels, rail)).IsEqualTo(!wide);
        const int halves = 2;
        var middle = TestDevicesWindow.MapPixel(new((double)width / halves, (double)height / halves), bounds, pixels);
        await Assert.That(middle).IsEqualTo(new PixelPoint(pixels.Width / halves, pixels.Height / halves));
        await Assert.That(TestDevicesWindow.MapPixel(default, bounds, pixels)).IsNull();
        await Assert.That(TestDevicesWindow.MapPixel(new(width, height), bounds, pixels)).IsNull();
    }

    /// <summary>Connecting releases the setup width and disconnecting restores device selection.</summary>
    /// <param name="width">Test window width.</param>
    /// <param name="height">Test window height.</param>
    /// <returns>The rendered workspace assertions.</returns>
    [Test]
    [Arguments(500, 480)]
    [Arguments(1120, 820)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task AdaptiveWorkspace(int width, int height) => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode();
        var model = Create(new(), node.Endpoint, static (_, _) => { });
        var window = new TestDevicesWindow(model) { Width = width, Height = height };
        window.Show();
        try
        {
            var setup = window.FindControl<ScrollViewer>("Setup")!;
            await Assert.That(setup.IsVisible).IsTrue();
            await ConnectAsync(model);
            window.UpdateLayout();
            await Assert.That(setup.IsVisible).IsFalse();
            await Assert.That(window.FindControl<Button>("DeviceHome")!.IsEffectivelyVisible).IsTrue();
            var viewport = window.FindControl<Border>("Viewport")!;
            var rail = window.FindControl<Border>("ToolRail")!;
            await Assert.That(viewport.Bounds.Intersects(rail.Bounds)).IsFalse();
            await Assert.That(viewport.Bounds.Right).IsEqualTo(window.ClientSize.Width);
            await Assert.That(viewport.Bounds.Bottom).IsEqualTo(window.ClientSize.Height);
            window.OnSettings(window, new());
            window.UpdateLayout();
            await Pictures.SaveAsync(window, $"device-settings-{width}");
            await Assert.That(setup.IsVisible).IsTrue();
            await Assert.That(viewport.Bounds.Intersects(setup.Bounds)).IsFalse();
            const int Halves = 2;
            await Assert.That(viewport.Bounds.Width).IsGreaterThan(window.ClientSize.Width / Halves);
            await Assert.That(viewport.Bounds.Height).IsGreaterThan(window.ClientSize.Height / Halves);
            window.OnFullScreen(window, new());
            await Assert.That(window.WindowState).IsEqualTo(WindowState.FullScreen);
            window.OnFullScreen(window, new());
            await Assert.That(window.WindowState).IsEqualTo(WindowState.Normal);
            await model.DisconnectAsync();
            await Assert.That(setup.IsVisible).IsTrue();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>The local frame is staged only on request and connected selection is fixed.</summary>
    /// <returns>The local attachment review.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task LiveFrameAttachesExactBytesAndLocksSelection() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        var connection = new DeviceConnection();
        string? title = null;
        IReadOnlyDictionary<string, byte[][]>? attached = null;
        var count = 0;
        await using var model = Create(connection, node.Endpoint, (name, files) =>
        {
            title = name;
            attached = files;
            count++;
        });
        model.Attach();
        await ConnectAsync(model);
        await Assert.That(model.Frame).IsNotNull();
        await Assert.That(count).IsEqualTo(0);
        var target = model.Target;
        model.Host = Other;
        model.Target = "Unreviewed";
        await Assert.That(model.Host).IsEqualTo(Node);
        await Assert.That(model.Target).IsEqualTo(target);
        model.Attach();
        await Assert.That(count).IsEqualTo(1);
        await Assert.That(title).IsEqualTo("Test device screenshot");
        await Assert.That(attached!.Count).IsEqualTo(1);
        await Assert.That(attached["screenshot"].Length).IsEqualTo(1);
        await Assert.That(attached["screenshot"][0].SequenceEqual(connection.Png)).IsTrue();
        await model.DisconnectAsync();
        model.Attach();
        await Assert.That(count).IsEqualTo(1);
        await Assert.That(connection.Disposed).IsTrue();
        await Assert.That(model.Frame).IsNull();
        await Assert.That(model.Ready).IsFalse();
        await Assert.That(model.Locked).IsFalse();
    });

    /// <summary>Each screenshot and gesture requires approval and review freezes local input.</summary>
    /// <param name="command">The worker operation.</param>
    /// <returns>The real paired relay exchanges.</returns>
    [Test]
    [Arguments(FrameCommand)]
    [Arguments(Gesture)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DenialAndApprovalReviewExactOperation(string command) => HeadlessApp.RunAsync(async () =>
    {
        await using var node = new TestNode();
        var connection = new DeviceConnection();
        await using var model = Create(connection, node.Endpoint, static (_, _) => { });
        await GrantAsync(model);
        using var timeout = new CancellationTokenSource(Wait.Patience);
        await Assert.That(await CallAsync(model, "status", timeout.Token)).Contains("OK Connected");
        await Assert.That(await CallAsync(model, "shell private", timeout.Token)).DoesNotContain("OK");
        await Assert.That(model.Pending).IsFalse();
        var denied = CallAsync(model, command, timeout.Token);
        await Wait.UntilAsync(() => model.Pending || denied.IsCompleted);
        await Assert.That(model.Pending).IsTrue();
        await Assert.That(denied.IsCompleted).IsFalse();
        await Assert.That(model.Ready).IsFalse();
        await Assert.That(model.Request).Contains(command == FrameCommand ? "share this entire screenshot" : command);
        var reviewed = model.Frame;
        var frames = connection.Frames;
        await model.InputAsync(Gesture);
        const int frozenInterval = 850;
        await Task.Delay(frozenInterval, timeout.Token);
        await Assert.That(model.Frame).IsSameReferenceAs(reviewed);
        await Assert.That(connection.Frames).IsEqualTo(frames);
        await Assert.That(connection.Actions).IsEmpty();
        model.Decide(false);
        await Assert.That(await denied).DoesNotContain("OK");
        await Assert.That(model.Pending).IsFalse();
        await Assert.That(model.Granted).IsTrue();
        var allowed = CallAsync(model, command, timeout.Token);
        await Wait.UntilAsync(() => model.Pending || allowed.IsCompleted);
        await Assert.That(model.Pending).IsTrue();
        model.Decide(true);
        var reply = await allowed;
        if (command == FrameCommand)
        {
            await Assert.That(reply).IsEqualTo($"OK {Convert.ToBase64String(connection.Png)}");
            await Assert.That(connection.Actions).IsEmpty();
        }
        else
        {
            await Assert.That(reply).IsEqualTo("OK Action completed.");
            await Assert.That(connection.Actions.SequenceEqual([command])).IsTrue();
        }

        await Assert.That(model.Pending).IsFalse();
        await Assert.That(model.Request).IsEmpty();
        await Assert.That(model.Granted).IsTrue();
    });

    /// <summary>Disconnect revokes a pending decision and clears all local image state.</summary>
    /// <returns>The interrupted worker exchange.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DisconnectCancelsPendingAndReleasesDevice() => HeadlessApp.RunAsync(static async () =>
    {
        await using var node = new TestNode();
        var connection = new DeviceConnection();
        await using var model = Create(connection, node.Endpoint, static (_, _) => { });
        await GrantAsync(model);
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var request = CallAsync(model, Gesture, timeout.Token);
        await Wait.UntilAsync(() => model.Pending || request.IsCompleted);
        await Assert.That(model.Pending).IsTrue();
        await model.DisconnectAsync();
        try
        {
            await Assert.That(await request).DoesNotContain("OK");
        }
        catch (IOException)
        {
            // Revocation may close the pipe before its negative reply is delivered.
        }

        model.Decide(true);
        await Assert.That(model.Connected).IsFalse();
        await Assert.That(model.Pending).IsFalse();
        await Assert.That(model.Granted).IsFalse();
        await Assert.That(model.Credential).IsEmpty();
        await Assert.That(model.Request).IsEmpty();
        await Assert.That(model.Frame).IsNull();
        await Assert.That(connection.Disposed).IsTrue();
        await Assert.That(connection.Actions).IsEmpty();
    });

    /// <summary>Creates a model with deterministic inventory and exclusive connection.</summary>
    /// <param name="connection">The fixture device.</param>
    /// <param name="endpoint">The paired worker.</param>
    /// <param name="attach">The draft attachment callback.</param>
    /// <returns>The injected model.</returns>
    private static TestDevicesViewModel Create(DeviceConnection connection, NodeEndpoint endpoint, Action<string, IReadOnlyDictionary<string, byte[][]>> attach) =>
        new(new() { [Node] = endpoint, [Other] = endpoint }, attach)
        {
            Discover = static (_, _) => Task.FromResult<(DeviceTarget[] Targets, string Notice)>(([new(Id, Phone)], Notice)),
            Open = (_, id, _) => id == Id ? Task.FromResult<IDeviceConnection>(connection) : Task.FromException<IDeviceConnection>(new InvalidOperationException("Unexpected target")),
        };

    /// <summary>Connects one discovered fixture and awaits the actual decoded image.</summary>
    /// <param name="model">The device model.</param>
    /// <returns>The connection.</returns>
    private static async Task ConnectAsync(TestDevicesViewModel model)
    {
        model.Host = Node;
        await model.DiscoverAsync().WaitAsync(Wait.Patience);
        model.Target = model.Targets[0];
        await model.ConnectAsync().WaitAsync(Wait.Patience);
        await Wait.UntilAsync(() => model.Ready || !model.Connected);
        await Assert.That(model.Ready).IsTrue();
    }

    /// <summary>Checks the narrow landscape preview with settings open.</summary>
    /// <param name="window">Device workspace.</param>
    /// <param name="viewport">Live device view.</param>
    /// <returns>The layout check.</returns>
    private static async Task CheckCompactSettingsAsync(TestDevicesWindow window, Border viewport)
    {
        var original = window.ClientSize;
        window.OnSettings(window, new());
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.UpdateLayout();
        await Pictures.SaveAsync(window, "android-compact-settings");
        await Assert.That(viewport.Bounds.Width).IsEqualTo(window.ClientSize.Width);
        window.OnSettings(window, new());
        window.Width = original.Width;
        window.Height = original.Height;
    }

    /// <summary>Verifies the optional portrait-locked Pixel launcher after testing a rotatable app.</summary>
    /// <param name="model">Connected emulator.</param>
    /// <param name="window">Live preview.</param>
    /// <returns>The lock notice check.</returns>
    private static async Task CheckLauncherAsync(TestDevicesViewModel model, TestDevicesWindow window)
    {
        if (Environment.GetEnvironmentVariable("AGENTGRID_PIXEL_LAUNCHER") != "1")
        {
            return;
        }

        await model.InputAsync(Portrait);
        await Wait.UntilAsync(() => model.Frame is { } frame && frame.PixelSize.Height > frame.PixelSize.Width);
        await model.InputAsync("home");
        var displayed = model.Frame;
        await Wait.UntilAsync(() => model.Ready && model.Frame != displayed);
        await model.InputAsync(Landscape);
        await Wait.UntilAsync(() => model.RotationNotice.Length > 0);
        await Assert.That(model.RotationNotice).Contains("lock rotation");
        await Pictures.SaveAsync(window, "android-locked-launcher");
    }

    /// <summary>Exercises provider discovery and one approved frame on the disposable Android device.</summary>
    /// <param name="node">Paired emulator host.</param>
    /// <param name="model">Connected device workspace.</param>
    /// <returns>The approval round trip.</returns>
    private static async Task CheckLiveGrantAsync(TestNode node, TestDevicesViewModel model)
    {
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var host = node.Settings.Id;
        var owner = Secrets.Hash(node.Endpoint.Token);
        var empty = string.Empty;
        var request = new RunRequest(Guid.NewGuid(), "provider", Node, empty, empty, PermissionLevel.ReadOnly, empty, empty, empty, empty, model.GrantTaskId, 0) { Device = model.Constraint };
        var prepared = await EmulatorAwareness.AddAsync(request, host, false, node.Folder, owner, timeout.Token);
        await Assert.That(prepared.Instructions).Contains(model.Constraint!.TargetId);
        model.Grant();
        await Wait.UntilAsync(() => model.Granted);
        var session = TaskDeviceRelay.Environment(request, host, false, node.Folder, owner)[TaskDeviceRelay.Variable].Split('.');
        var capture = BrowserPipe.CallAsync(session[0], session[1], "device.frame", timeout.Token);
        await Wait.UntilAsync(() => model.Pending || capture.IsCompleted);
        await Assert.That(model.Pending).IsTrue();
        model.Decide(true);
        var response = await capture;
        await Assert.That(response.StartsWith("OK iVBOR", StringComparison.Ordinal)).IsTrue();
        model.Stop();
    }

    /// <summary>Connects the private worker relay.</summary>
    /// <param name="model">The model.</param>
    /// <returns>The published grant.</returns>
    private static async Task GrantAsync(TestDevicesViewModel model)
    {
        await ConnectAsync(model);
        model.AgentNode = Node;
        model.Grant();
        await Wait.UntilAsync(() => model.Granted);
        await Assert.That(model.Credential).IsNotEmpty();
    }

    /// <summary>Uses the actual authenticated worker pipe.</summary>
    /// <param name="model">The scoped grant owner.</param>
    /// <param name="command">The device operation.</param>
    /// <param name="token">The deadline.</param>
    /// <returns>The worker response.</returns>
    private static Task<string> CallAsync(TestDevicesViewModel model, string command, CancellationToken token)
    {
        var credential = model.Credential.Split('.');
        return BrowserPipe.CallAsync(credential[0], credential[1], $"device.{command}", token);
    }

    /// <summary>Supplies valid image bytes and records executed device operations.</summary>
    private sealed class DeviceConnection : IDeviceConnection
    {
        /// <summary>Gets the exact streamed bytes.</summary>
        internal byte[] Png { get; } = CreatePng();

        /// <summary>Gets a value indicating whether the device loses the input acknowledgement.</summary>
        internal bool FailInput { get; init; }

        /// <summary>Gets the executed gestures.</summary>
        internal List<string> Actions { get; } = [];

        /// <summary>Gets the frame request count.</summary>
        internal int Frames { get; private set; }

        /// <summary>Gets whether the lease was released.</summary>
        internal bool Disposed { get; private set; }

        /// <inheritdoc/>
        public Task<byte[]> ExecuteAsync(string command, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (command == FrameCommand)
            {
                Frames++;
                return Task.FromResult(Png);
            }

            Actions.Add(command);
            if (FailInput)
            {
                throw new IOException("private device details");
            }

            return Task.FromResult<byte[]>([]);
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }

        /// <summary>Encodes pixels for the actual Avalonia decoder.</summary>
        /// <returns>A valid PNG.</returns>
        private static byte[] CreatePng()
        {
            const int dimension = 2;
            const int quality = 100;
            using var bitmap = new SKBitmap(dimension, dimension);
            bitmap.Erase(SKColors.White);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, quality);
            return data.ToArray();
        }
    }
}
