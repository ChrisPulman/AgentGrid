// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Text.Json;
using AgentGrid.Engine.TestDevices;

namespace AgentGrid.Tests;

/// <summary>Exercises simulator discovery and targeted Appium input without real devices.</summary>
internal sealed class IosDeviceTests
{
    /// <summary>WebDriver action array property.</summary>
    private const string ActionsProperty = "actions";

    /// <summary>PNG header fixture size.</summary>
    private const int FrameLength = 24;

    /// <summary>Expected mapped horizontal start point.</summary>
    private const int StartPointX = 100;

    /// <summary>Expected mapped vertical start point.</summary>
    private const int StartPointY = 200;

    /// <summary>Expected mapped horizontal end point.</summary>
    private const int EndPointX = 300;

    /// <summary>Expected mapped vertical end point.</summary>
    private const int EndPointY = 400;

    /// <summary>The selected simulator identity.</summary>
    private const string Udid = "11111111-2222-3333-4444-555555555555";

    /// <summary>Booted, shutdown and non-iOS simulator inventory.</summary>
    private static readonly byte[] _inventory = """
        {"devices":{"com.apple.CoreSimulator.SimRuntime.iOS-18-0":[
        {"name":"iPhone","udid":"11111111-2222-3333-4444-555555555555","state":"Booted","isAvailable":true},
        {"name":"Off","udid":"11111111-2222-3333-4444-666666666666","state":"Shutdown","isAvailable":true}],
        "com.apple.CoreSimulator.SimRuntime.tvOS-18-0":[
        {"name":"TV","udid":"11111111-2222-3333-4444-777777777777","state":"Booted","isAvailable":true}]}}
        """u8.ToArray();

    /// <summary>Only simulator setup gets the longer cold-start deadline.</summary>
    /// <returns>The setup limit checks.</returns>
    [Test]
    internal async Task SimulatorStartupBudget()
    {
        var standard = DeviceServer.StartupTimeout(string.Empty, null);
        const string simulator = $"ios:{Udid}";
        await Assert.That(DeviceServer.StartupTimeout(simulator, null)).IsGreaterThan(standard);
        await Assert.That(DeviceServer.StartupTimeout("android:device", null)).IsEqualTo(standard);
        await Assert.That(DeviceServer.StartupTimeout(simulator, TimeSpan.Zero)).IsEqualTo(TimeSpan.Zero);
    }

    /// <summary>Discovery excludes shutdown simulators and other Apple platforms.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task DiscoverySelectsBootedIosOnly()
    {
        using var document = JsonDocument.Parse(_inventory);
        var targets = IosDriver.ReadTargets(document.RootElement);
        await Assert.That(targets.Length).IsEqualTo(1);
        await Assert.That(targets[0].Id).IsEqualTo($"ios:{Udid}");
        await Assert.That(targets[0].Name).IsEqualTo("iPhone");
    }

    /// <summary>A host without Xcode exposes setup guidance without launching tools.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task UnsupportedHostReturnsPrerequisites()
    {
        using var handler = new AppiumHandler();
        using var client = CreateClient(handler);
        var driver = new IosDriver(client, static (_, _, _) => throw new InvalidOperationException("Tools must not run."), false);
        var inventory = await driver.DiscoverAsync(CancellationToken.None);
        await Assert.That(inventory.Targets.Length).IsEqualTo(0);
        await Assert.That(inventory.Notice.Contains("XCUITest", StringComparison.Ordinal)).IsTrue();
        await Assert.That(async () => await driver.OpenAsync("ios:invalid", CancellationToken.None)).Throws<ArgumentException>();
    }

    /// <summary>Separates simulator inventory failures from local automation service failures.</summary>
    /// <returns>The discovery diagnostics.</returns>
    [Test]
    internal async Task IdentifiesFailedPrerequisite()
    {
        using var handler = new AppiumHandler();
        using var client = CreateClient(handler);
        var unavailable = new IosDriver(client, static (_, _, _) => throw new IOException(), true);
        var timedOut = new IosDriver(client, static (_, _, _) => throw new IOException("Timeout", new OperationCanceledException()), true);
        var malformed = new IosDriver(client, static (_, _, _) => Task.FromResult("{}"u8.ToArray()), true);
        await Assert.That((await unavailable.DiscoverAsync(default)).Notice).Contains("xcrun");
        await Assert.That((await timedOut.DiscoverAsync(default)).Notice).Contains("timed out");
        await Assert.That((await malformed.DiscoverAsync(default)).Notice).Contains("unreadable");
        await Assert.That(handler.SessionBody).IsEmpty();
    }

    /// <summary>Session capabilities preserve the chosen simulator and cleanup deletes its session.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task SessionTargetsExactUdidAndDeletesOnDisconnect()
    {
        using var handler = new AppiumHandler();
        using var client = CreateClient(handler);
        var driver = new IosDriver(client, static (_, _, _) => Task.FromResult(_inventory), true);
        var session = await driver.OpenAsync($"ios:{Udid}", CancellationToken.None);
        using var sessionReply = JsonDocument.Parse(handler.SessionBody);
        var match = sessionReply.RootElement.GetProperty("capabilities").GetProperty("alwaysMatch");
        await Assert.That(match.GetProperty("appium:udid").GetString()).IsEqualTo(Udid);
        await Assert.That(match.GetProperty("appium:screenshotQuality").GetInt32()).IsEqualTo(0);
        await Assert.That(match.GetProperty("appium:noReset").GetBoolean()).IsTrue();
        await Assert.That(match.GetProperty("appium:automationName").GetString()).IsEqualTo("XCUITest");
        await session.DisposeAsync();
        await session.DisposeAsync();
        await Assert.That(handler.Deletes).IsEqualTo(1);
    }

    /// <summary>Touch input converts Retina screenshot coordinates to WebDriver points.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task GesturesScalePixelsAndOrientationIsForwarded()
    {
        using var handler = new AppiumHandler();
        using var client = CreateClient(handler);
        await using var session = new IosSession(client, "selected");
        var frame = await session.ExecuteAsync("frame", CancellationToken.None);
        await Assert.That(frame.Length).IsEqualTo(FrameLength);
        await session.ExecuteAsync("tap 200 400", CancellationToken.None);
        using var tap = JsonDocument.Parse(handler.ActionsBody);
        var move = tap.RootElement.GetProperty(ActionsProperty)[0].GetProperty(ActionsProperty)[0];
        await Assert.That(move.GetProperty("x").GetInt32()).IsEqualTo(StartPointX);
        await Assert.That(move.GetProperty("y").GetInt32()).IsEqualTo(StartPointY);
        await session.ExecuteAsync("swipe 200 400 600 800", CancellationToken.None);
        using var swipe = JsonDocument.Parse(handler.ActionsBody);
        var end = swipe.RootElement.GetProperty(ActionsProperty)[0].GetProperty(ActionsProperty)[2];
        await Assert.That(end.GetProperty("x").GetInt32()).IsEqualTo(EndPointX);
        await Assert.That(end.GetProperty("y").GetInt32()).IsEqualTo(EndPointY);
        await session.ExecuteAsync("landscape", CancellationToken.None);
        await Assert.That(handler.OrientationBody).IsEqualTo("{\"orientation\":\"LANDSCAPE\"}");
        await session.ExecuteAsync("portrait", CancellationToken.None);
        await Assert.That(handler.OrientationBody).IsEqualTo("{\"orientation\":\"PORTRAIT\"}");
    }

    /// <summary>Unsupported commands fail before sending input.</summary>
    /// <returns>The test task.</returns>
    [Test]
    internal async Task InvalidCommandsDoNotSendInput()
    {
        using var handler = new AppiumHandler();
        using var client = CreateClient(handler);
        await using var session = new IosSession(client, "selected");
        await Assert.That(async () => await session.ExecuteAsync("tap -1 4", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(async () => await session.ExecuteAsync("shell anything", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(async () => await session.ExecuteAsync("tap 800 4", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(handler.ActionsBody).IsEqualTo(string.Empty);
    }

    /// <summary>Creates an independent transport for an in-memory Appium fixture.</summary>
    /// <param name="handler">The isolated fixture.</param>
    /// <returns>The fixture-owned HTTP client.</returns>
    private static HttpClient CreateClient(AppiumHandler handler) => new(handler) { BaseAddress = new("http://127.0.0.1:4723/") };

    /// <summary>In-memory Appium protocol fixture.</summary>
    private sealed class AppiumHandler : HttpMessageHandler
    {
        /// <summary>Gets the requested capabilities.</summary>
        internal string SessionBody { get; private set; } = string.Empty;

        /// <summary>Gets the latest pointer actions.</summary>
        internal string ActionsBody { get; private set; } = string.Empty;

        /// <summary>Gets the latest orientation request.</summary>
        internal string OrientationBody { get; private set; } = string.Empty;

        /// <summary>Gets the number of deleted sessions.</summary>
        internal int Deletes { get; private set; }

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            var response = "{\"value\":null}";
            if (path == "/status")
            {
                response = "{\"value\":{\"ready\":true}}";
            }
            else if (request.Method == HttpMethod.Delete)
            {
                Deletes++;
            }
            else if (path == "/session")
            {
                SessionBody = body;
                response = "{\"value\":{\"sessionId\":\"selected\"}}";
            }
            else if (path.EndsWith("/screenshot", StringComparison.Ordinal))
            {
                byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, 3, 32, 0, 0, 6, 64];
                response = $$"""{"value":"{{Convert.ToBase64String(png)}}"}""";
            }
            else if (path.EndsWith("/rect", StringComparison.Ordinal))
            {
                response = "{\"value\":{\"width\":400,\"height\":800}}";
            }
            else if (path.EndsWith("/actions", StringComparison.Ordinal))
            {
                ActionsBody = body;
            }
            else if (path.EndsWith("/orientation", StringComparison.Ordinal))
            {
                OrientationBody = body;
            }

            return new(HttpStatusCode.OK) { Content = new StringContent(response) };
        }
    }
}
