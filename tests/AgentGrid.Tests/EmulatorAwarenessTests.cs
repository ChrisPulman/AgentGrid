// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.TestDevices;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks factual emulator awareness and its local execution boundary.</summary>
internal sealed class EmulatorAwarenessTests
{
    /// <summary>Unmodified provider context.</summary>
    private const string Original = "Standing instructions";

    /// <summary>Shared approved Android target identity.</summary>
    private const string AndroidTarget = "android:emulator-5554";

    /// <summary>One authorized ADB transport.</summary>
    private const string OnlineEmulator = "emulator-5554 device transport_id:1";

    /// <summary>Cloud jobs, remote nodes and unknown hosts must not even probe local devices.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ExcludesNonlocalExecution()
    {
        var host = Guid.NewGuid();
        var request = Request(host);
        var calls = 0;
        Task<DeviceInventory> Discover(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            calls++;
            throw new InvalidOperationException("Must not probe.");
        }

        var cloud = await EmulatorAwareness.AddAsync(request, host, true, Discover, static () => false, CancellationToken.None);
        var remote = await EmulatorAwareness.AddAsync(request, Guid.NewGuid(), false, Discover, static () => false, CancellationToken.None);
        var unknown = await EmulatorAwareness.AddAsync(Request(Guid.Empty), Guid.Empty, false, Discover, static () => false, CancellationToken.None);
        await Assert.That(cloud.Instructions).IsEqualTo(Original);
        await Assert.That(remote.Instructions).IsEqualTo(Original);
        await Assert.That(unknown.Instructions).IsEqualTo(Original);
        await Assert.That(calls).IsEqualTo(0);
    }

    /// <summary>Only live authorized local emulator transports produce a presence claim.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ReportsRealEmulatorsWithoutLeakingInventory()
    {
        var host = Guid.NewGuid();
        var driver = Driver("""
            List of devices attached
            emulator-5554 device model:private_model transport_id:1
            emulator-5556 offline model:offline transport_id:2
            emulator-5558 unauthorized model:unauthorized transport_id:3
            phone device model:private_phone transport_id:4
            127.0.0.1:5555 device model:network transport_id:5
            emulator-invalid device model:invalid transport_id:6
            """);
        var result = await EmulatorAwareness.AddAsync(Request(host), host, false, driver.DiscoverAsync, static () => false, CancellationToken.None);
        await Assert.That(result.Instructions).Contains("1 running authorized emulator(s)");
        await Assert.That(result.Instructions).Contains("not approved");
        await Assert.That(result.Instructions).Contains("never grant access yourself");
        await Assert.That(result.Instructions).Contains(Original);
        await Assert.That(result.Instructions.Contains("private_", StringComparison.Ordinal)).IsFalse();
        await Assert.That(result.Instructions.Contains("emulator-5554", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Existing owner approval changes guidance, and does not imply a device reservation.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ReflectsExistingApproval()
    {
        var host = Guid.NewGuid();
        var driver = Driver(OnlineEmulator);
        var result = await EmulatorAwareness.AddAsync(Request(host), host, false, driver.DiscoverAsync, static () => true, CancellationToken.None);
        await Assert.That(result.Instructions).Contains("has host-owner approval");
        await Assert.That(result.Instructions).Contains("approval may be revoked");
        await Assert.That(result.Instructions).Contains("not a reservation");
    }

    /// <summary>Physical devices and disconnected emulators do not advertise emulator testing.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task DoesNotAdvertiseAbsentEmulators()
    {
        var host = Guid.NewGuid();
        var driver = Driver("phone device transport_id:1\nemulator-5554 offline transport_id:2");
        var result = await EmulatorAwareness.AddAsync(Request(host), host, false, driver.DiscoverAsync, static () => throw new InvalidOperationException("No device."), CancellationToken.None);
        await Assert.That(result.Instructions).IsEqualTo(Original);
    }

    /// <summary>Missing adb leaves the provider available without exposing the failure details.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task IgnoresUnavailableDiscovery()
    {
        var host = Guid.NewGuid();
        var result = await EmulatorAwareness.AddAsync(
            Request(host),
            host,
            false,
            static _ => Task.FromException<DeviceInventory>(new IOException("private tool path")),
            static () => false,
            CancellationToken.None);
        await Assert.That(result.Instructions).IsEqualTo(Original);
    }

    /// <summary>An optional discovery timeout leaves ordinary provider execution available.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task BoundsDiscoveryWait()
    {
        var host = Guid.NewGuid();
        var observed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<DeviceInventory> Discover(CancellationToken token)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new([], string.Empty);
            }
            finally
            {
                _ = observed.TrySetResult(token.IsCancellationRequested);
            }
        }

        var result = await EmulatorAwareness.AddAsync(Request(host), host, false, Discover, static () => false, CancellationToken.None);
        await Assert.That(result.Instructions).IsEqualTo(Original);
        await Assert.That(await observed.Task.WaitAsync(Wait.Patience)).IsTrue();
    }

    /// <summary>Stopping the run during discovery remains a cancellation rather than starting a provider.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task PreservesRunCancellation()
    {
        var host = Guid.NewGuid();
        using var ending = new CancellationTokenSource();
        await ending.CancelAsync();
        var cancelled = false;
        try
        {
            _ = await EmulatorAwareness.AddAsync(Request(host), host, false, Task.FromCanceled<DeviceInventory>, static () => false, ending.Token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        await Assert.That(cancelled).IsTrue();
    }

    /// <summary>Exercises production local discovery when an authorized emulator is running.</summary>
    /// <returns>The provider instructions.</returns>
    [Test]
    internal async Task LiveEmulatorPresence()
    {
        if (Environment.GetEnvironmentVariable("AGENTGRID_LIVE_EMULATOR") != "1")
        {
            Skip.Test("Requires an authorized local Android emulator.");
            return;
        }

        using var folder = new TestFolder();
        var host = Guid.NewGuid();
        var result = await EmulatorAwareness.AddAsync(Request(host), host, false, folder.Path, null, CancellationToken.None);
        await Assert.That(result.Instructions).Contains("running authorized");
        await Assert.That(result.Instructions).Contains("not approved");
    }

    /// <summary>Cloud context never carries a selected host or target.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RemovesCloudSelection()
    {
        var host = Guid.NewGuid();
        var request = Request(host) with { Device = new(host, AndroidTarget) };
        var result = await EmulatorAwareness.AddAsync(
            request,
            host,
            true,
            static _ => throw new InvalidOperationException("No probe."),
            static () => throw new InvalidOperationException("No consent check."),
            CancellationToken.None);
        await Assert.That(result.Device is null).IsTrue();
        await Assert.That(result.Instructions).IsEqualTo(Original);
    }

    /// <summary>Paired workers see only approved local options, including booted iOS simulators.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ReportsApprovedRemoteSelection()
    {
        var host = Guid.NewGuid();
        const string target = "ios:12345678-1234-1234-1234-123456789abc";
        var request = Request(Guid.Empty) with { Device = new(host, target) };
        var result = await EmulatorAwareness.AddAsync(
            request,
            host,
            false,
            static _ => Task.FromResult(new DeviceInventory([new(target, "private name"), new(AndroidTarget, "private phone")], string.Empty)),
            static () => true,
            CancellationToken.None);
        await Assert.That(result.Instructions).Contains("2 running authorized emulator(s)");
        await Assert.That(result.Instructions).Contains($"Use the task-selected emulator {target}");
        await Assert.That(result.Instructions).Contains("agentgrid-node test-devices status");
        await Assert.That(result.Instructions.Contains("private", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Absent and foreign device selections must never suggest using a different device.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task UnavailableOrForeignDevice()
    {
        var host = Guid.NewGuid();
        var request = Request(host) with { Device = new(host, AndroidTarget) };
        var missing = await EmulatorAwareness.AddAsync(request, host, false, Driver(string.Empty).DiscoverAsync, static () => true, CancellationToken.None);
        await Assert.That(missing.Instructions).Contains("could not be confirmed");
        await Assert.That(missing.Instructions).DoesNotContain(AndroidTarget);
        var foreign = await EmulatorAwareness.AddAsync(
            request,
            Guid.NewGuid(),
            false,
            static _ => throw new InvalidOperationException("No probe."),
            static () => true,
            CancellationToken.None);
        await Assert.That(foreign.Instructions).Contains("belongs to another host");
        await Assert.That(foreign.Instructions).DoesNotContain(AndroidTarget);
    }

    /// <summary>Missing explicit selections cannot silently fall back to another connected emulator.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RejectsStaleSelection()
    {
        var host = Guid.NewGuid();
        var request = Request(host) with { Device = new(host, "android:emulator-5556") };
        var result = await EmulatorAwareness.AddAsync(request, host, false, Driver(OnlineEmulator).DiscoverAsync, static () => true, CancellationToken.None);
        await Assert.That(result.Instructions).Contains("task-selected emulator is unavailable");
        await Assert.That(result.Instructions).Contains("do not substitute another device");
    }

    /// <summary>Multiple devices require a deliberate choice before automatic task testing.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task ChoosesFromApprovedOptionsForMultipleDevices()
    {
        var host = Guid.NewGuid();
        var request = Request(host) with { Device = new(host, "auto") };
        var driver = Driver("emulator-5554 device transport_id:1\nemulator-5556 device transport_id:2");
        var result = await EmulatorAwareness.AddAsync(request, host, false, driver.DiscoverAsync, static () => true, CancellationToken.None);
        await Assert.That(result.Instructions).Contains("Choose the best matching listed emulator");
        await Assert.That(result.Instructions).Contains("tell the user which target ID you chose and why");
        await Assert.That(result.Instructions).Contains("Request an approved AgentGrid session for that chosen ID");
    }

    /// <summary>Unapproved explicit and automatic selections disclose no device identifiers.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task HidesUnapprovedSelectedIdentifiers()
    {
        var host = Guid.NewGuid();
        var driver = Driver("emulator-5554 device transport_id:1\nemulator-5556 device transport_id:2");
        foreach (var selection in new[] { "auto", AndroidTarget })
        {
            var request = Request(host) with { Device = new(host, selection) };
            var result = await EmulatorAwareness.AddAsync(request, host, false, driver.DiscoverAsync, static () => false, CancellationToken.None);
            await Assert.That(result.Instructions.Contains("emulator-5554", StringComparison.Ordinal)).IsFalse();
            await Assert.That(result.Instructions.Contains("emulator-5556", StringComparison.Ordinal)).IsFalse();
            await Assert.That(result.Instructions.Contains("Choose the best matching", StringComparison.Ordinal)).IsFalse();
            await Assert.That(result.Instructions).Contains("never grant access yourself");
        }
    }

    /// <summary>Consent revoked during discovery removes all remote device context.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RechecksRemoteConsent()
    {
        var host = Guid.NewGuid();
        const int expectedChecks = 2;
        var checks = 0;
        bool Allows()
        {
            checks++;
            return checks == 1;
        }

        var result = await EmulatorAwareness.AddAsync(Request(Guid.Empty), host, false, Driver(OnlineEmulator).DiscoverAsync, Allows, CancellationToken.None);
        await Assert.That(result.Instructions).IsEqualTo(Original);
        await Assert.That(checks).IsEqualTo(expectedChecks);
    }

    /// <summary>Creates an authenticated-local request shape for the boundary tests.</summary>
    /// <param name="host">Master host identity.</param>
    /// <returns>The provider request.</returns>
    private static RunRequest Request(Guid host) =>
        new(Guid.NewGuid(), "agent", "Agent", string.Empty, string.Empty, PermissionLevel.ReadOnly, string.Empty, Original, "task", string.Empty, Guid.Empty, 0) { MasterHostId = host };

    /// <summary>Uses the production authorized-transport parser with deterministic adb output.</summary>
    /// <param name="output">adb device inventory.</param>
    /// <returns>The Android adapter.</returns>
    private static AndroidDriver Driver(string output) => new((_, _, _) => Task.FromResult(Encoding.UTF8.GetBytes(output)));
}
