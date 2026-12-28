// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Engine.TestDevices;

namespace AgentGrid.Tests;

/// <summary>Checks Android transport selection and bounded device commands without attached hardware.</summary>
internal sealed class AndroidDeviceTests
{
    /// <summary>The selected physical device identifier.</summary>
    private const string PhoneId = "android:phone";

    /// <summary>The portrait command.</summary>
    private const string Portrait = "portrait";

    /// <summary>Only authorized physical devices and emulators are discoverable.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task DiscoversAuthorizedDevices()
    {
        var fake = new AndroidProcess();
        var inventory = await new AndroidDriver(fake.RunAsync).DiscoverAsync(CancellationToken.None);
        const int authorizedDeviceCount = 2;
        await Assert.That(inventory.Targets.Length).IsEqualTo(authorizedDeviceCount);
        await Assert.That(inventory.Targets[0].Id).IsEqualTo("android:emulator-5554");
        await Assert.That(inventory.Targets[1].Name).IsEqualTo("Pixel 9");
    }

    /// <summary>Frames stay binary and every operation targets the selected transport.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task CapturesAndSendsPixelInput()
    {
        var fake = new AndroidProcess();
        await using var session = await new AndroidDriver(fake.RunAsync).OpenAsync(PhoneId, CancellationToken.None);
        var frame = await session.ExecuteAsync("frame", CancellationToken.None);
        const byte pngSignature = 137;
        await Assert.That(frame[0]).IsEqualTo(pngSignature);
        _ = await session.ExecuteAsync("tap 20 30", CancellationToken.None);
        await Assert.That(fake.LastCommand).IsEqualTo("-t 8 shell input tap 20 30");
        _ = await session.ExecuteAsync("swipe 1 2 3 4", CancellationToken.None);
        await Assert.That(fake.LastCommand).IsEqualTo("-t 8 shell input swipe 1 2 3 4");
    }

    /// <summary>A hold uses a stationary swipe with a fixed duration.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task HoldsAtCoordinates()
    {
        var fake = new AndroidProcess();
        await using var session = await new AndroidDriver(fake.RunAsync).OpenAsync(PhoneId, CancellationToken.None);
        var result = await session.ExecuteAsync("hold 12 34", CancellationToken.None);
        await Assert.That(result.Length).IsEqualTo(0);
        await Assert.That(fake.LastCommand).IsEqualTo("-t 8 shell input swipe 12 34 12 34 650");
    }

    /// <summary>Navigation uses only the corresponding fixed Android key event.</summary>
    /// <param name="command">The navigation operation.</param>
    /// <param name="key">The fixed adb key code.</param>
    /// <returns>The assertions.</returns>
    [Test]
    [Arguments("back", "KEYCODE_BACK")]
    [Arguments("home", "KEYCODE_HOME")]
    [Arguments("recents", "KEYCODE_APP_SWITCH")]
    internal async Task SendsNavigationKey(string command, string key)
    {
        var fake = new AndroidProcess();
        await using var session = await new AndroidDriver(fake.RunAsync).OpenAsync(PhoneId, CancellationToken.None);
        var result = await session.ExecuteAsync(command, CancellationToken.None);
        await Assert.That(result.Length).IsEqualTo(0);
        await Assert.That(fake.LastCommand).IsEqualTo($"-t 8 shell input keyevent {key}");
    }

    /// <summary>Rotation control restores the original free rotation setting on disconnect.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RestoresRotation()
    {
        var fake = new AndroidProcess();
        var session = await new AndroidDriver(fake.RunAsync).OpenAsync(PhoneId, CancellationToken.None);
        _ = await session.ExecuteAsync("landscape", CancellationToken.None);
        await Assert.That(fake.LastCommand).IsEqualTo("-t 8 shell wm user-rotation lock 1");
        _ = await session.ExecuteAsync(Portrait, CancellationToken.None);
        await Assert.That(fake.LastCommand).IsEqualTo("-t 8 shell wm user-rotation lock 0");
        await session.DisposeAsync();
        await Assert.That(fake.LastCommand).IsEqualTo("-t 8 shell wm user-rotation free");
    }

    /// <summary>A preexisting rotation lock retains its exact rotation on disconnect.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RestoresExistingRotationLock()
    {
        var fake = new AndroidProcess { Rotation = "lock 3" };
        var session = await new AndroidDriver(fake.RunAsync).OpenAsync(PhoneId, CancellationToken.None);
        _ = await session.ExecuteAsync(Portrait, CancellationToken.None);
        await session.DisposeAsync();
        await Assert.That(fake.LastCommand).IsEqualTo("-t 8 shell wm user-rotation lock 3");
    }

    /// <summary>Unsupported rotation state prevents changes that cannot be restored.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RejectsUnrestorableRotation()
    {
        var fake = new AndroidProcess { Rotation = "unsupported" };
        await using var session = await new AndroidDriver(fake.RunAsync).OpenAsync(PhoneId, CancellationToken.None);
        await Assert.That(async () => await session.ExecuteAsync(Portrait, CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>A reconnect invalidates an existing session instead of selecting the replacement transport.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RejectsChangedTransport()
    {
        var fake = new AndroidProcess();
        await using var session = await new AndroidDriver(fake.RunAsync).OpenAsync(PhoneId, CancellationToken.None);
        fake.Transport = "9";
        await Assert.That(async () => await session.ExecuteAsync("tap 1 2", CancellationToken.None)).Throws<IOException>();
    }

    /// <summary>Commands cannot introduce shell fragments or invalid coordinates.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RejectsInvalidInput()
    {
        var fake = new AndroidProcess();
        var driver = new AndroidDriver(fake.RunAsync);
        await Assert.That(async () => await driver.OpenAsync("android:phone;reboot", CancellationToken.None)).Throws<ArgumentException>();
        await using var session = await driver.OpenAsync(PhoneId, CancellationToken.None);
        await Assert.That(async () => await session.ExecuteAsync("tap -1 2", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(async () => await session.ExecuteAsync("tap 1 2;reboot", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(async () => await session.ExecuteAsync("shell reboot", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(async () => await session.ExecuteAsync("back;reboot", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(async () => await session.ExecuteAsync("home KEYCODE_POWER", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(async () => await session.ExecuteAsync("keyevent KEYCODE_POWER", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(async () => await session.ExecuteAsync("hold 1 2 1000", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(async () => await session.ExecuteAsync("hold -1 2", CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(async () => await session.ExecuteAsync("hold 1 2;reboot", CancellationToken.None)).Throws<ArgumentException>();
    }

    /// <summary>An isolated adb process transcript.</summary>
    private sealed class AndroidProcess
    {
        /// <summary>Gets or sets the currently connected phone transport.</summary>
        internal string Transport { get; set; } = "8";

        /// <summary>Gets or sets the phone's reported rotation policy.</summary>
        internal string Rotation { get; set; } = "free";

        /// <summary>Gets the latest process arguments.</summary>
        internal string LastCommand { get; private set; } = string.Empty;

        /// <summary>Answers fixed adb requests without a subprocess.</summary>
        /// <param name="executable">The requested executable.</param>
        /// <param name="arguments">The requested arguments.</param>
        /// <param name="token">Cancels execution.</param>
        /// <returns>The simulated process output.</returns>
        internal Task<byte[]> RunAsync(string executable, string[] arguments, CancellationToken token)
        {
            ArgumentOutOfRangeException.ThrowIfNotEqual(executable, "adb");
            token.ThrowIfCancellationRequested();
            LastCommand = string.Join(' ', arguments);
            if (arguments[0] == "devices")
            {
                return Task.FromResult(Encoding.UTF8.GetBytes($"""
                    List of devices attached
                    emulator-5554 device model:Emulator transport_id:7
                    phone device model:Pixel_9 transport_id:{Transport}
                    locked unauthorized transport_id:10
                    lost offline transport_id:11
                    """));
            }

            const int commandIndex = 2;
            return Task.FromResult(arguments[commandIndex] == "exec-out" ? Convert.FromHexString("89504E470D0A1A0A") : Encoding.UTF8.GetBytes($"{Rotation}\n"));
        }
    }
}
