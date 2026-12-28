// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;

namespace AgentGrid.Engine.TestDevices;

/// <summary>Connects booted iOS simulators through a local Appium XCUITest server.</summary>
internal sealed class IosDriver : IDeviceDriver
{
    /// <summary>Device identity prefix.</summary>
    private const string Prefix = "ios:";

    /// <summary>Bounded local transport shared by drivers.</summary>
    private static readonly HttpClient _sharedClient = CreateClient();

    /// <summary>The Appium transport.</summary>
    private readonly HttpClient _client;

    /// <summary>The platform tool runner.</summary>
    private readonly Func<string, string[], CancellationToken, Task<byte[]>> _run;

    /// <summary>Whether this host supports Xcode simulator tools.</summary>
    private readonly bool _supported;

    /// <summary>Initializes a new instance of the <see cref="IosDriver"/> class.</summary>
    internal IosDriver()
        : this(_sharedClient, DeviceProcess.RunAsync, OperatingSystem.IsMacOS())
    {
    }

    /// <summary>Initializes a new instance of the <see cref="IosDriver"/> class.</summary>
    /// <param name="client">The loopback Appium client.</param>
    /// <param name="run">The process transport.</param>
    /// <param name="supported">Whether simulator tools are available on this platform.</param>
    internal IosDriver(HttpClient client, Func<string, string[], CancellationToken, Task<byte[]>> run, bool supported)
    {
        _client = client;
        _run = run;
        _supported = supported;
    }

    /// <inheritdoc/>
    public async Task<DeviceInventory> DiscoverAsync(CancellationToken token)
    {
        if (!_supported)
        {
            return new([], "iOS simulators require macOS, Xcode and local Appium with the XCUITest driver on port 4723.");
        }

        DeviceTarget[] targets;
        try
        {
            var data = await _run("xcrun", ["simctl", "list", "devices", "booted", "-j"], token).ConfigureAwait(false);
            using var devices = JsonDocument.Parse(data);
            targets = ReadTargets(devices.RootElement);
        }
        catch (IOException exception)
        {
            return new([], exception.InnerException is OperationCanceledException
                ? "Xcode simulator discovery timed out. Wait for the simulator to finish booting and retry."
                : "Xcode could not list booted simulators. Check xcrun simctl list devices booted -j on this Mac.");
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new([], "Xcode returned an unreadable simulator list. Check the selected Xcode tools.");
        }

        return await CheckAppiumAsync(targets, token).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">The selected identity is invalid.</exception>
    /// <exception cref="IOException">The simulator is unavailable or session creation failed.</exception>
    public async Task<IDeviceSession> OpenAsync(string id, CancellationToken token)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal) || !Guid.TryParseExact(id.AsSpan(Prefix.Length), "D", out _))
        {
            throw new ArgumentException("Select a booted iOS simulator UDID.", nameof(id));
        }

        var inventory = await DiscoverAsync(token).ConfigureAwait(false);
        var found = false;
        foreach (var target in inventory.Targets)
        {
            found |= string.Equals(target.Id, id, StringComparison.Ordinal);
        }

        if (!found)
        {
            throw new IOException($"The selected iOS simulator is unavailable. {inventory.Notice}");
        }

        var udid = id[Prefix.Length..];
        var body = $$$$"""
            {"capabilities":{"alwaysMatch":{"platformName":"iOS","appium:automationName":"XCUITest","appium:udid":"{{{{udid}}}}","appium:noReset":true,"appium:screenshotQuality":0}}}
            """;
        using var response = await IosSession.SendAsync(_client, HttpMethod.Post, "session", body, token).ConfigureAwait(false);
        var sessionId = response.RootElement.GetProperty("value").GetProperty("sessionId").GetString();
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            throw new IOException("Appium did not return an iOS session identifier.");
        }

        return new IosSession(_client, sessionId);
    }

    /// <summary>Reads available, booted iOS simulator targets without modifying simulator state.</summary>
    /// <param name="root">The simctl response.</param>
    /// <returns>The booted simulators.</returns>
    internal static DeviceTarget[] ReadTargets(JsonElement root)
    {
        var targets = new List<DeviceTarget>();
        foreach (var runtime in root.GetProperty("devices").EnumerateObject())
        {
            if (!runtime.Name.Contains(".iOS-", StringComparison.Ordinal))
            {
                continue;
            }

            AddRuntimeTargets(runtime.Value, targets);
        }

        return [.. targets];
    }

    /// <summary>Creates a strictly loopback Appium HTTP transport.</summary>
    /// <returns>The bounded transport.</returns>
    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false, CheckCertificateRevocationList = true };
        return new(handler) { BaseAddress = new("http://127.0.0.1:4723/"), Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>Checks the Appium readiness status.</summary>
    /// <param name="root">The status reply.</param>
    /// <returns>Whether the server accepts sessions.</returns>
    private static bool IsReady(JsonElement root) =>
        root.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Object && value.TryGetProperty("ready", out var ready) && ready.GetBoolean();

    /// <summary>Adds available booted devices in one iOS runtime.</summary>
    /// <param name="runtime">The runtime device array.</param>
    /// <param name="targets">The destination inventory.</param>
    private static void AddRuntimeTargets(JsonElement runtime, List<DeviceTarget> targets)
    {
        foreach (var device in runtime.EnumerateArray())
        {
            if (device.GetProperty("state").GetString() != "Booted" || !device.GetProperty("isAvailable").GetBoolean())
            {
                continue;
            }

            var udid = device.GetProperty("udid").GetString();
            if (!Guid.TryParseExact(udid, "D", out _))
            {
                continue;
            }

            targets.Add(new($"{Prefix}{udid}", device.GetProperty("name").GetString() ?? "iOS simulator"));
        }
    }

    /// <summary>Checks the local automation service after Xcode has returned its inventory.</summary>
    /// <param name="targets">Booted Xcode simulators.</param>
    /// <param name="token">Discovery lifetime.</param>
    /// <returns>Usable simulators or local service guidance.</returns>
    private async Task<DeviceInventory> CheckAppiumAsync(DeviceTarget[] targets, CancellationToken token)
    {
        try
        {
            using var status = await IosSession.SendAsync(_client, HttpMethod.Get, "status", null, token).ConfigureAwait(false);
            if (!IsReady(status.RootElement))
            {
                return new([], "Local Appium is not ready. Start Appium with the XCUITest driver on port 4723.");
            }

            return new(targets, targets.Length == 0 ? "Boot an iOS simulator in Xcode. Appium XCUITest must be installed locally." : string.Empty);
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            return new([], "Cannot reach Appium. Start Appium with the XCUITest driver on port 4723 on this Mac.");
        }
    }
}
