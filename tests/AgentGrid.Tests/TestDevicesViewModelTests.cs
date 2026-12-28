// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Tests.Fakes;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Exercises local device review and explicitly approved worker actions.</summary>
[NotInParallel]
internal sealed class TestDevicesViewModelTests
{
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

    /// <summary>One permitted gesture.</summary>
    private const string Gesture = "tap 1 1";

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
        inventory.SetResult(([new(Id, "Phone")], Notice));
        await discovery.WaitAsync(Wait.Patience);
        await Assert.That(model.Targets.Length).IsEqualTo(1);
        await Assert.That(model.Status).Contains(Notice);
        model.Target = model.Targets[0];
        model.Host = Other;
        await Assert.That(model.Targets).IsEmpty();
        await Assert.That(model.Target).IsNull();
        await Assert.That(model.Locked).IsFalse();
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
            Discover = static (_, _) => Task.FromResult<(DeviceTarget[] Targets, string Notice)>(([new(Id, "Phone")], Notice)),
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
