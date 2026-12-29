// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Settings;
using AgentGrid.Engine.TestDevices;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests device scope across leaders, continuation and recovery.</summary>
internal sealed class TaskDeviceRoutingTests
{
    /// <summary>The orchestrator's display name.</summary>
    private const string LeaderName = "leader";

    /// <summary>Delegated and orchestrating providers resolve the original pairing on the selected device host.</summary>
    /// <param name="worker">Whether the target belongs to a delegated worker.</param>
    /// <returns>Two authenticated node launches.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task PairedDeviceHostReceivesGrant(bool worker)
    {
        const string plan = FakeDriver.PlanMark + """{"tasks":[{"id":"a","node":"n1","prompt":"test the app"}]}""";
        await using var grid = await TestGrid.StartAsync("Studio", "Builder");
        var index = worker ? 1 : 0;
        var selected = grid.Nodes[index];
        var other = grid.Nodes[1 - index];
        DeviceGrants.Set(selected.Folder, string.Empty, true);
        var device = new TaskDevice(selected.Settings.Id, "android:emulator-5574");
        var request = grid.Create(plan, [0], [1]) with { Device = device };
        using var lifetime = new CancellationTokenSource(Wait.Patience);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var relay = BrowserRelay.RunAsync(
            selected.Endpoint,
            Guid.NewGuid().ToString("N"),
            Secrets.CreateToken(),
            static (_, _) => Task.FromResult("denied"),
            ready.SetResult,
            lifetime.Token,
            (request.TaskId, device));
        try
        {
            await ready.Task.WaitAsync(lifetime.Token);
            _ = grid.Masters[0].Link.StartTask(request);
            await grid.Masters[0].ReachAsync(request.TaskId, RunPhase.Completed);
            await Assert.That(selected.Driver.ReceivedDeviceGrant).IsTrue();
            await Assert.That(other.Driver.ReceivedDeviceGrant).IsFalse();
            await Assert.That(selected.Driver.Requests.ToArray()[0].Device).IsEqualTo(device);
            await Assert.That(other.Driver.Requests.ToArray()[0].Device).IsNull();
        }
        finally
        {
            await lifetime.CancelAsync();
            try
            {
                await relay;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
                // The approved relay ended with the test.
            }
        }
    }

    /// <summary>Only a local provider on the selected execution host gets the identifier.</summary>
    /// <returns>The routing assertions.</returns>
    [Test]
    internal async Task RoutesOnlyToOwningLocalExecution()
    {
        var device = new TaskDevice(Guid.NewGuid(), "emulator-5554");
        await Assert.That(TaskDeviceRouting.Select(device, device.HostId, false)).IsEqualTo(device);
        await Assert.That(TaskDeviceRouting.Select(device, Guid.NewGuid(), false)).IsNull();
        await Assert.That(TaskDeviceRouting.Select(device, device.HostId, true)).IsNull();
        await Assert.That(TaskDeviceRouting.Select(null, device.HostId, false)).IsNull();
    }

    /// <summary>Queued work uses its explicit selection, and recovery preserves that selection across takeover.</summary>
    /// <returns>The persistence assertions.</returns>
    [Test]
    internal async Task QueueAndRecoveryKeepSelection()
    {
        var leader = Profile(Guid.NewGuid(), LeaderName);
        var successor = Profile(Guid.NewGuid(), "successor");
        var selected = new TaskDevice(successor.HostId, "auto");
        var state = new TaskState
        {
            Request = new(Guid.NewGuid(), "task", [leader, successor], [], string.Empty, string.Empty)
            { Device = new(leader.HostId, "old-device"), MasterHostId = Guid.NewGuid() },
            IsFinished = true,
            End = new(RunPhase.Completed, RunFailure.None, string.Empty),
            Queue = [new(Guid.NewGuid(), "next") { Device = selected }],
        };
        var next = state.CreateNext()!;
        await Assert.That(next.Request.Device).IsEqualTo(selected);
        var restored = JsonSerializer.Deserialize(JsonSerializer.Serialize(next, EngineJsonContext.Default.TaskState), EngineJsonContext.Default.TaskState)!;
        restored.Active = 1;
        await Assert.That(restored.Request.Device).IsEqualTo(selected);
        await Assert.That(restored.Leader.HostId).IsEqualTo(successor.HostId);
        await Assert.That(restored.Request.MasterHostId).IsEqualTo(state.Request.MasterHostId);
        restored.IsFinished = true;
        restored.End = new(RunPhase.Completed, RunFailure.None, string.Empty);
        restored.SetQueue([new(restored.Request.TaskId, "without device")]);
        await Assert.That(restored.CreateNext()!.Request.Device).IsNull();
    }

    /// <summary>A remote leader learns which node can test without receiving a device identifier.</summary>
    /// <returns>The guidance assertions.</returns>
    [Test]
    internal async Task GuidanceNamesWorkerWithoutDeviceIdentifier()
    {
        using var folder = new TestFolder();
        var store = new NodeStore(folder.Path);
        var self = new NodeIdentity(Guid.NewGuid(), LeaderName, string.Empty, string.Empty, []);
        var leader = Profile(self.Id, LeaderName);
        var worker = Profile(Guid.NewGuid(), "worker");
        await using var hosts = new PeerHosts(self, static () => new NodeEndpoint(["localhost"], 1, string.Empty, string.Empty), new(store), static (_, _, _) => { }, TimeProvider.System);
        var request = new TaskRequest(Guid.NewGuid(), "test", [leader], [worker], string.Empty, string.Empty)
        { Device = new(worker.HostId, "private-device-identifier") };
        var state = new TaskState { Request = request };
        var text = new PromptWriter(state, hosts).WriteInstructions();
        await Assert.That(text).Contains("Delegate emulator testing to n1");
        await Assert.That(text.Contains("private-device-identifier", StringComparison.Ordinal)).IsFalse();
        await Assert.That(text.Contains(worker.HostId.ToString(), StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Creates a local provider profile.</summary>
    /// <param name="host">Its execution host.</param>
    /// <param name="name">Its name.</param>
    /// <returns>The profile.</returns>
    private static NodeProfile Profile(Guid host, string name) => new(host, "fake", name, string.Empty, string.Empty, PermissionLevel.Full, string.Empty, string.Empty);
}
