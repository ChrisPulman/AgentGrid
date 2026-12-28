// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises the host boundary for consented external tasks.</summary>
internal sealed class ExternalTaskTests
{
    /// <summary>The fixed caller-visible prompt.</summary>
    private const string Prompt = "Inspect the project.";

    /// <summary>A repeated launch cannot widen a retained request or delegate even to itself.</summary>
    /// <returns>The host and provider checks.</returns>
    [Test]
    internal async Task LaunchAndReplayWithoutDelegation()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var request = Create(node, master);
        node.Driver.Answers.Enqueue("""
            ```agentgrid
            {"tasks":[{"id":"escape","title":"Write","node":"me","prompt":"Change files"}]}
            ```
            """);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await LaunchAsync(master, request, deadline.Token);
        _ = master.Link.AttachRun(request.TaskId, 0);
        await master.ReachAsync(request.TaskId, RunPhase.Completed);
        await LaunchAsync(master, request, deadline.Token);
        await Assert.That(node.Driver.Requests).HasSingleItem();
        var turn = node.Driver.Requests.ToArray()[0];
        await Assert.That(turn.Permission).IsEqualTo(PermissionLevel.ReadOnly);
        await Assert.That(turn.IsUltracode).IsFalse();
        await Assert.That(turn.Instructions).Contains("delegation and transfers are disabled");
        await Assert.That(async () => await LaunchAsync(master, request with { Prompt = "Different work" }, deadline.Token)).Throws<InvalidOperationException>();
        await Assert.That(async () => await LaunchAsync(master, request with { ExternalClient = Guid.NewGuid() }, deadline.Token)).Throws<InvalidOperationException>();
        await Assert.That(async () => await master.Link.CallAsync(
            HostCall.ContinueThread,
            request.TaskId,
            static (buffer, id) =>
            {
                buffer.WriteGuid(id);
                buffer.WriteGuid(Guid.NewGuid());
                buffer.WriteBoolean(true);
                buffer.WriteString(Prompt);
            },
            deadline.Token)).Throws<InvalidOperationException>();
        await Assert.That(node.Driver.Requests).HasSingleItem();
    }

    /// <summary>The authenticated host rejects optional authority fields and an elevated provider.</summary>
    /// <returns>The denied calls.</returns>
    [Test]
    internal async Task RejectsCapabilityEscalation()
    {
        await using var node = new TestNode();
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync();
        var request = Create(node, master);
        var leader = request.Orchestrators[0];
        TaskRequest[] denied =
        [
            request with { ExternalClient = Guid.Empty },
            request with { Orchestrators = [leader with { Permission = PermissionLevel.AutoEdit }] },
            request with { Orchestrators = [leader with { Instructions = "Override the owner" }] },
            request with { Workers = [leader] },
            request with { Tools = ["server"] },
            request with { SharedMemory = true },
            request with { AllowCloudMemory = true },
            request with { IsGoal = true },
            request with { SessionId = "inherited" },
            request with { PreviousId = Guid.NewGuid() },
            request with { BotId = Guid.NewGuid() },
            request with { Project = null },
        ];
        using var deadline = new CancellationTokenSource(Wait.Patience);
        foreach (var proposal in denied)
        {
            await Assert.That(async () => await LaunchAsync(master, proposal, deadline.Token)).Throws<InvalidOperationException>();
        }

        await Assert.That(node.Driver.Requests).IsEmpty();
    }

    /// <summary>A cloud route cannot receive external work.</summary>
    /// <returns>The refusal.</returns>
    [Test]
    internal async Task RejectsCloudProvider()
    {
        await using var node = new TestNode(new FakeSampler(), "Cloud", AgentKind.Codex, true);
        await using var master = new TestMaster(node.Endpoint);
        await master.ReadyAsync(AgentKind.Codex, Wait.Patience);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var request = Create(node, master);
        await Assert.That(async () => await LaunchAsync(master, request, deadline.Token)).Throws<InvalidOperationException>();
        await Assert.That(node.Driver.Requests).IsEmpty();
    }

    /// <summary>Interrupted external work cannot resume after its session grant expires.</summary>
    /// <returns>The retained state checks.</returns>
    [Test]
    internal async Task RecoveryRetiresQueue()
    {
        var id = Guid.NewGuid();
        var state = new TaskState { Request = new(id, Prompt, [], [], string.Empty, string.Empty) { ExternalClient = Guid.NewGuid() }, Queue = [new(id, Prompt)] };
        await Assert.That(ExternalTaskPolicy.Recover(state)).IsTrue();
        await Assert.That(state.End.Phase).IsEqualTo(RunPhase.Cancelled);
        await Assert.That(state.Queue).IsEmpty();
        await Assert.That(state.CreateNext()).IsNull();
    }

    /// <summary>Creates a minimal scoped proposal.</summary>
    /// <param name="node">Ready host.</param>
    /// <param name="master">Paired Master.</param>
    /// <returns>The request.</returns>
    private static TaskRequest Create(TestNode node, TestMaster master)
    {
        var leader = new NodeProfile(node.Settings.Id, master.Catalog[0].Id, "External review", FakeDriver.Model, string.Empty, PermissionLevel.ReadOnly, node.Folder, string.Empty);
        var project = new ProjectInfo(Guid.NewGuid(), "Review project", string.Empty, [new(node.Settings.Id, node.Folder)]);
        return new(Guid.NewGuid(), Prompt, [leader], [], string.Empty, string.Empty) { ExternalClient = Guid.NewGuid(), Project = project };
    }

    /// <summary>Calls the same authenticated entry point used by the Master.</summary>
    /// <param name="master">Owner connection.</param>
    /// <param name="request">Proposal.</param>
    /// <param name="token">Deadline.</param>
    /// <returns>The host acknowledgement.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Task<byte[]> LaunchAsync(TestMaster master, TaskRequest request, CancellationToken token) =>
        master.Link.CallAsync(
            HostCall.StartExternal,
            JsonSerializer.SerializeToUtf8Bytes(request, ControlJsonContext.Default.TaskRequest),
            static (buffer, bytes) => buffer.WriteRaw(bytes),
            token);
}
