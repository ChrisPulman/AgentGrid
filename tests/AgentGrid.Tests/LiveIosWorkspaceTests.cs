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
            await model.InputAsync("portrait");
            await Wait.UntilAsync(() => model.Frame is { } frame && frame.PixelSize.Height > frame.PixelSize.Width);
            await Pictures.SaveAsync(window, "ios-portrait");
            await model.InputAsync("tap 100 150");
            await model.InputAsync("swipe 400 800 400 400");
            await model.InputAsync("landscape");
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
}
