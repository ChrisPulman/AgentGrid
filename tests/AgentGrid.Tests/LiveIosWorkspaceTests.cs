// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Engine.TestDevices;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the Master workspace against a dedicated Xcode simulator.</summary>
[NotInParallel]
internal sealed class LiveIosWorkspaceTests
{
    /// <summary>Exercises simulator discovery, rendering, input, rotation and cleanup through a paired node.</summary>
    /// <returns>The live workspace checks.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task SimulatorWorkspace() => HeadlessApp.RunAsync(static async () =>
    {
        var id = Environment.GetEnvironmentVariable("AGENTGRID_TEST_SIMULATOR");
        if (string.IsNullOrEmpty(id))
        {
            Skip.Test("Requires an explicitly selected disposable iOS simulator.");
            return;
        }

        await Assert.That(OperatingSystem.IsMacOS()).IsTrue();
        await Assert.That(Guid.TryParseExact(id, "D", out _)).IsTrue();
        await using var node = new TestNode();
        DeviceGrants.Set(node.Folder, string.Empty, true);
        const string Host = "Simulator host";
        var model = new TestDevicesViewModel(new() { [Host] = node.Endpoint }, static (_, _) => { }) { Host = Host };
        var window = new TestDevicesWindow(model);
        window.Show();
        try
        {
            await model.DiscoverAsync();
            model.Target = Array.Find(model.Targets, target => target.EndsWith($"ios:{id}", StringComparison.Ordinal));
            await Assert.That(model.Target).IsNotNull().Because(model.Status);
            await model.ConnectAsync();
            await Wait.UntilAsync(() => model.Ready || !model.Connected);
            await Assert.That(model.Ready).IsTrue().Because(model.Status);
            var documents = await VerifyGesturesAsync(model, id);
            await RefreshAsync(model);
            await Pictures.SaveAsync(window, "ios-portrait");
            var rotated = Path.Combine(documents, "landscape");
            await Assert.That(File.Exists(rotated)).IsFalse();
            await model.InputAsync("landscape");
            await Wait.UntilAsync(() => File.Exists(rotated));
            await RefreshAsync(model);
            await Wait.UntilAsync(() => model.Frame is { } frame && frame.PixelSize.Width > frame.PixelSize.Height);
            await Pictures.SaveAsync(window, "ios-landscape");
            await Assert.That(model.Connected).IsTrue();
        }
        finally
        {
            await model.DisconnectAsync();
            window.Close();
            DeviceGrants.Set(node.Folder, string.Empty, false);
        }

        await Assert.That(model.Connected).IsFalse();
        await Assert.That(model.Frame).IsNull();
    });

    /// <summary>Confirms receipt inside the simulator application after each gesture.</summary>
    /// <param name="model">The connected Master.</param>
    /// <param name="id">The newly created simulator.</param>
    /// <returns>The simulator app directory containing gesture and rotation receipts.</returns>
    private static async Task<string> VerifyGesturesAsync(TestDevicesViewModel model, string id)
    {
        const string Bundle = "org.agentgrid.simulatorprobe";
        var container = await DeviceProcess.RunAsync("xcrun", ["simctl", "get_app_container", id, Bundle, "data"], CancellationToken.None);
        var documents = Path.Combine(System.Text.Encoding.UTF8.GetString(container).Trim(), "Documents");
        var tap = Path.Combine(documents, "tap");
        var swipe = Path.Combine(documents, "swipe");
        await Assert.That(File.Exists(tap) || File.Exists(swipe)).IsFalse();
        _ = await DeviceProcess.RunAsync("xcrun", ["simctl", "launch", id, Bundle], CancellationToken.None);
        var ready = Path.Combine(documents, "ready");
        await Wait.UntilAsync(() => File.Exists(ready));
        await model.InputAsync("portrait");
        await Wait.UntilAsync(() => model.Frame is { } frame && frame.PixelSize.Height > frame.PixelSize.Width);
        await model.InputAsync("tap 300 450");
        await Wait.UntilAsync(() => File.Exists(tap));
        await Assert.That(await File.ReadAllTextAsync(tap)).IsEqualTo("tap");
        var previous = model.Frame;
        await Wait.UntilAsync(() => model.Frame != previous && model.Ready);
        await model.InputAsync("swipe 400 800 400 400");
        await Wait.UntilAsync(() => File.Exists(swipe));
        await Assert.That(await File.ReadAllTextAsync(swipe)).IsEqualTo("swipe");
        return documents;
    }

    /// <summary>Discard any frame already in flight when the simulator acknowledged the change.</summary>
    /// <param name="model">Connected Master workspace.</param>
    /// <returns>A fresh frame after the pending capture.</returns>
    private static async Task RefreshAsync(TestDevicesViewModel model)
    {
        var previous = model.Frame;
        await Wait.UntilAsync(() => model.Frame != previous && model.Ready);
        var pending = model.Frame;
        await Wait.UntilAsync(() => model.Frame != pending && model.Ready);
    }
}
