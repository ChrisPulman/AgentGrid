// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.TestDevices;

namespace AgentGrid.Tests;

/// <summary>Checks that provider capabilities cannot cross authorization boundaries.</summary>
internal sealed class TaskDeviceRelayTests
{
    /// <summary>Authenticated fixture owner.</summary>
    private const string Owner = "owner";

    /// <summary>Only an exact live task-owner-host-profile match receives the private environment.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RequiresEveryBoundaryAndCurrentConsent()
    {
        var host = Guid.NewGuid();
        var task = Guid.NewGuid();
        var node = Guid.NewGuid().ToString("N");
        var device = new TaskDevice(host, "android:emulator-5554");
        var request = Request(task, device);
        using var lifetime = new CancellationTokenSource();
        using var registration = TaskDeviceRelay.Register(node, Owner, task, device, "private-capability", lifetime.Token);
        static IReadOnlyDictionary<string, string> Resolve(RunRequest value, Guid execution, bool cloud, string profile, string? owner, bool allowed = true) =>
            TaskDeviceRelay.Environment(value, execution, cloud, profile, owner, () => allowed);
        await Assert.That(Resolve(request, host, false, node, Owner)[TaskDeviceRelay.Variable]).IsEqualTo("private-capability");
        await Assert.That(Resolve(request with { Device = null }, host, false, node, Owner).Count).IsEqualTo(1);
        await Assert.That(Resolve(request with { TaskId = Guid.NewGuid() }, host, false, node, Owner).Count).IsEqualTo(0);
        await Assert.That(Resolve(request, host, false, node, "other-owner").Count).IsEqualTo(0);
        await Assert.That(Resolve(request, host, false, node, null).Count).IsEqualTo(0);
        await Assert.That(Resolve(request, Guid.NewGuid(), false, node, Owner).Count).IsEqualTo(0);
        await Assert.That(Resolve(request, host, false, $"{node}other", Owner).Count).IsEqualTo(0);
        await Assert.That(Resolve(request, host, true, node, Owner).Count).IsEqualTo(0);
        await Assert.That(Resolve(request, host, false, node, Owner, false).Count).IsEqualTo(0);
        await Assert.That(Resolve(request with { Device = device with { TargetId = "android:emulator-5556" } }, host, false, node, Owner).Count).IsEqualTo(0);
        var moved = TaskDeviceRouting.Select(device with { HostId = Guid.NewGuid() }, host, false);
        await Assert.That(Resolve(request with { Device = moved }, host, false, node, Owner).Count).IsEqualTo(0);
        await lifetime.CancelAsync();
        await Assert.That(Resolve(request, host, false, node, Owner).Count).IsEqualTo(0);
    }

    /// <summary>An automatic selection must have one unambiguous live grant and disposal revokes it.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task RequiresUnambiguousAutomaticSelection()
    {
        var host = Guid.NewGuid();
        var task = Guid.NewGuid();
        var node = Guid.NewGuid().ToString("N");
        var first = new TaskDevice(host, "android:emulator-5554");
        var request = Request(task, new(host, "auto"));
        var registration = TaskDeviceRelay.Register(node, Owner, task, first, "first", CancellationToken.None);
        IReadOnlyDictionary<string, string> Resolve() => TaskDeviceRelay.Environment(request, host, false, node, Owner, static () => true);
        await Assert.That(Resolve().Count).IsEqualTo(1);
        var second = TaskDeviceRelay.Register(node, Owner, task, first with { TargetId = "android:emulator-5556" }, "second", CancellationToken.None);
        await Assert.That(Resolve().Count).IsEqualTo(0);
        second.Dispose();
        await Assert.That(Resolve().Count).IsEqualTo(1);
        registration.Dispose();
        await Assert.That(Resolve().Count).IsEqualTo(0);
    }

    /// <summary>Creates one provider request without credentials.</summary>
    /// <param name="task">Stable captured task.</param>
    /// <param name="device">Selected emulator.</param>
    /// <returns>The provider request.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static RunRequest Request(Guid task, TaskDevice device) =>
        new(Guid.NewGuid(), "agent", "Agent", string.Empty, string.Empty, PermissionLevel.ReadOnly, string.Empty, string.Empty, string.Empty, string.Empty, task, 0) { Device = device };
}
