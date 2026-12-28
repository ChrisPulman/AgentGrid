// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.TestDevices;

/// <summary>Routes requests to the platform owning a device.</summary>
internal sealed class DeviceDriver : IDeviceDriver
{
    /// <summary>Android Debug Bridge adapter.</summary>
    private readonly AndroidDriver _android = new();

    /// <summary>Apple Simulator adapter.</summary>
    private readonly IosDriver _ios = new();

    /// <inheritdoc/>
    public async Task<DeviceInventory> DiscoverAsync(CancellationToken token)
    {
        var android = await ProbeAsync(_android, "Check Android SDK platform-tools and device authorization.", token).ConfigureAwait(false);
        if (!OperatingSystem.IsMacOS())
        {
            return android;
        }

        var ios = await ProbeAsync(_ios, "Check Xcode and Appium XCUITest on this Mac.", token).ConfigureAwait(false);
        return new([.. android.Targets, .. ios.Targets], $"{android.Notice} {ios.Notice}".Trim());
    }

    /// <inheritdoc/>
    /// <exception cref="IOException">The platform identifier is not supported.</exception>
    public Task<IDeviceSession> OpenAsync(string id, CancellationToken token)
    {
        if (id.StartsWith("android:", StringComparison.Ordinal))
        {
            return _android.OpenAsync(id, token);
        }

        return OperatingSystem.IsMacOS() && id.StartsWith("ios:", StringComparison.Ordinal)
            ? _ios.OpenAsync(id, token)
            : throw new IOException("Unsupported device platform.");
    }

    /// <summary>Keeps the other platform available if a tool is missing.</summary>
    /// <param name="driver">Platform adapter.</param>
    /// <param name="notice">Fallback guidance.</param>
    /// <param name="token">Request lifetime.</param>
    /// <returns>Inventory for one platform.</returns>
    private static async Task<DeviceInventory> ProbeAsync(IDeviceDriver driver, string notice, CancellationToken token)
    {
        try
        {
            return await driver.DiscoverAsync(token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or HttpRequestException or System.Text.Json.JsonException)
        {
            return new([], notice);
        }
    }
}
