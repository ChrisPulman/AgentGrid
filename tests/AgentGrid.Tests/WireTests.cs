// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;

namespace AgentGrid.Tests;

/// <summary>Tests the wire format.</summary>
internal sealed class WireTests
{
    /// <summary>The provider command used in requests.</summary>
    private const string ReviewCommand = "review";

    /// <summary>The bytes that a catalog with one agent without models has more than in the last version: two empty texts, an empty usage list and the hosted agent flag.</summary>
    private const int NewCatalogBytes = 4;

    /// <summary>The bytes for an unknown disk, which hosts before version 0.4 do not send.</summary>
    private const int NewDiskBytes = 17;

    /// <summary>The bytes of the two identifiers that tell which task a run goes on with.</summary>
    private const int NewTaskBytes = 32;

    /// <summary>The optional independent branch source identifier.</summary>
    private const int BranchBytes = 16;

    /// <summary>The bytes that a run without a leader and a project has more than in the last version: an empty text and an empty identifier.</summary>
    private const int NewRunBytes = 17;

    /// <summary>The length of a prompt that needs a larger buffer.</summary>
    private const int LongPrompt = 100_000;

    /// <summary>The port in tickets.</summary>
    private const int Port = 5000;

    /// <summary>The length of a fingerprint.</summary>
    private const int FingerprintLength = 64;

    /// <summary>A load to send.</summary>
    private static readonly NodeStatus _status = new(12.5, long.MaxValue, 5, 1, 2, 3, HostPressure.MemoryBound, 4);

    /// <summary>Limits to send.</summary>
    private static readonly NodeLimits _limits = new(4, 80, 1024, 512, PermissionLevel.AutoEdit);

    /// <summary>A message that the receiver would refuse is never sent, and the ones around it stay whole.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TooLargeMessageIsRefused()
    {
        using var buffer = new FrameBuffer();
        var start = buffer.BeginFrame(MessageKind.Confirm);
        buffer.WriteVarint(1);
        buffer.EndFrame(start);
        var length = buffer.Length;
        start = buffer.BeginFrame(MessageKind.Call);
        buffer.WriteRaw(new byte[ProtocolLimits.MaxPayload + 1]);
        await Assert.That(() => buffer.EndFrame(start)).Throws<IOException>();
        await Assert.That(buffer.Length).IsEqualTo(length);
    }

    /// <summary>Optional routes preserve the previous wire prefix and match the correct run.</summary>
    /// <returns>The compatibility checks.</returns>
    [Test]
    internal async Task LeaderRouteRoundTrip()
    {
        var task = new RunSummary(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Running, "Review");
        var other = task with { RunId = Guid.NewGuid() };
        var route = new LeaderRoute(Guid.NewGuid(), "agent-a", "example", "low");
        var previous = Encode(new[] { other, task }, WireCodec.WriteRuns);
        var current = Encode(new[] { other, task with { Route = route } }, WireCodec.WriteRuns);
        await Assert.That(current.AsSpan().StartsWith(previous)).IsTrue();
        await Assert.That(WireCodec.ReadRuns(previous)[1].Route).IsNull();
        var restored = WireCodec.ReadRuns(current);
        await Assert.That(restored[0].Route).IsNull();
        await Assert.That(restored[1].Route).IsEqualTo(route);

        var device = new TaskDevice(Guid.NewGuid(), "auto");
        var extended = Encode(new[] { other with { Device = device }, task with { Route = route } }, WireCodec.WriteRuns);
        await Assert.That(extended.AsSpan().StartsWith(current)).IsTrue();
        var devices = WireCodec.ReadRuns(extended);
        await Assert.That(devices[0].Device).IsEqualTo(device);
        await Assert.That(devices[1].Device).IsNull();
        await Assert.That(devices[1].Route).IsEqualTo(route);
        var queued = Encode(new[] { other with { Device = device } }, WireCodec.WriteRuns);
        await Assert.That(WireCodec.ReadRuns(queued)[0].Device).IsEqualTo(device);
    }

    /// <summary>Device selection appends to the existing request format and accepts older requests.</summary>
    /// <param name="target">Automatic selection or an exact virtual device identifier.</param>
    /// <returns>The compatibility assertions.</returns>
    [Test]
    [Arguments("auto")]
    [Arguments("emulator-5554")]
    [Arguments("A30C8B69-330D-4DBC-9B63-7853EBEFAD84")]
    internal async Task DeviceRequestRoundTrip(string target)
    {
        var request = new RunRequest(Guid.NewGuid(), "a", "agent", "model", "low", PermissionLevel.Full, "folder", "rules", "task", string.Empty, Guid.NewGuid(), 1);
        var device = new TaskDevice(Guid.NewGuid(), target);
        foreach (var previous in new[] { request, request with { ProviderCommand = ReviewCommand }, request with { ToolProjectId = Guid.NewGuid() } })
        {
            var current = previous with { Device = device };
            var oldBytes = Encode(previous, WireCodec.WriteRequest);
            var newBytes = Encode(current, WireCodec.WriteRequest);
            await Assert.That(newBytes.AsSpan().StartsWith(oldBytes)).IsTrue();
            await Assert.That(WireCodec.ReadRequest(oldBytes).Device).IsNull();
            var restored = WireCodec.ReadRequest(newBytes);
            await Assert.That(restored).IsEqualTo(current with { Attachments = restored.Attachments, Files = restored.Files });
            await Assert.That(() => WireCodec.ReadRequest(newBytes.AsSpan(0, newBytes.Length - 1))).Throws<InvalidDataException>();
        }
    }

    /// <summary>Task and queue persistence retain the host scope independently of the user's host.</summary>
    /// <returns>The persistence assertions.</returns>
    [Test]
    internal async Task DeviceTaskJsonRoundTrip()
    {
        var device = new TaskDevice(Guid.NewGuid(), "auto");
        var request = new TaskRequest(Guid.NewGuid(), "test", [], [], string.Empty, string.Empty)
        { MasterHostId = Guid.NewGuid(), Device = device };
        var json = JsonSerializer.Serialize(request, ControlJsonContext.Default.TaskRequest);
        var restored = JsonSerializer.Deserialize(json, ControlJsonContext.Default.TaskRequest)!;
        await Assert.That(restored.Device).IsEqualTo(device);
        await Assert.That(restored.MasterHostId).IsEqualTo(request.MasterHostId);
        const string LegacyJson = """
            {"taskId":"00000000-0000-0000-0000-000000000001","prompt":"test","orchestrators":[],"workers":[],"sessionId":"","history":""}
            """;
        var legacy = JsonSerializer.Deserialize(LegacyJson, ControlJsonContext.Default.TaskRequest)!;
        await Assert.That(legacy.Device).IsNull();
        var queue = new TaskQueue(request.TaskId, [new(request.TaskId, "next") { Device = device }]);
        var queued = JsonSerializer.Deserialize(JsonSerializer.Serialize(queue, ControlJsonContext.Default.TaskQueue), ControlJsonContext.Default.TaskQueue)!;
        await Assert.That(queued.Tasks[0].Device).IsEqualTo(device);
    }

    /// <summary>Messages survive a round trip.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MessagesRoundTrip()
    {
        var request = new RunRequest(Guid.NewGuid(), "a", "Ünï", "m", "high", PermissionLevel.Full, "C:/x", "be brief", new('x', LongPrompt), "s", Guid.NewGuid(), 1)
        {
            ProjectId = Guid.NewGuid(),
            Commit = "abc",
            Attachments = [new("hash", "a.png", "image/png", LongPrompt)],
            MasterHostId = Guid.NewGuid(),
            IsUltracode = true,
            ProviderCommand = ReviewCommand,
            ToolProjectId = Guid.NewGuid(),
            Device = new(Guid.NewGuid(), "auto"),
            StartByUtc = DateTimeOffset.UnixEpoch,
            MemoryBinding = new(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid()),
            SharedMemory = true,
            AllowCloudMemory = true,
        };
        var model = new ModelInfo("m", "M", "d", IsDefault: true, ["low", "high"]) { FullId = "m-1", DefaultEffort = "low", HasUltracode = true };
        var agent = new AgentInstallation("i", AgentKind.Codex, "Codex", "1", string.Empty, [model], DateTimeOffset.UnixEpoch.AddDays(1))
        {
            Skills = [new("paint", "Paints")],
            Commands = [new("review", "Review changes")],
            Servers = ["files"],
            Account = AccountState.NoCredits,
            NewVersion = "2",
            UpdateCommand = "npm install -g codex",
            Usage = [new("Weekly", 1, 1, IsForAll: true), new("Model", UsageWindow.Full, 0, IsForAll: false)],
        };

        var received = WireCodec.ReadRequest(Encode(request, WireCodec.WriteRequest));
        await Assert.That(received).IsEqualTo(request with { Attachments = received.Attachments, Files = received.Files });
        await Assert.That(received.Attachments).IsEquivalentTo(request.Attachments);
        await Assert.That(WireCodec.ReadStatus(Encode(_status, static (buffer, value) => WireCodec.WriteStatus(buffer, value)))).IsEqualTo(_status);
        await Assert.That(WireCodec.ReadLimits(Encode(_limits, WireCodec.WriteLimits))).IsEqualTo(_limits);
        var project = new ProjectInfo(Guid.NewGuid(), "Demo", "https://example.com/demo.git", [new(Guid.NewGuid(), "C:/demo"), new(Guid.NewGuid(), "/home/demo")]);
        var run = new RunSummary(request.RunId, IsTask: true, Guid.NewGuid(), 1, RunPhase.Running, "go")
        {
            Leader = "Claude Code on here",
            Project = project,
            PreviousId = Guid.NewGuid(),
            OrderId = Guid.NewGuid(),
        };
        var runs = WireCodec.ReadRuns(Encode(new[] { run with { Project = null }, run }, WireCodec.WriteRuns));
        await Assert.That(runs[0]).IsEqualTo(run with { Project = null });
        await Assert.That(runs[1].Project!.Folders).IsEquivalentTo(project.Folders);
        await Assert.That(runs[1] with { Project = null }).IsEqualTo(runs[0]);
        var copy = WireCodec.ReadCatalog(Encode(new[] { agent }, WireCodec.WriteCatalog))[0];
        await Assert.That(copy).IsEqualTo(agent with { Models = copy.Models, Commands = copy.Commands, Skills = copy.Skills, Servers = copy.Servers, Usage = copy.Usage });
        await Assert.That(copy.Commands).IsEquivalentTo(agent.Commands);
        await Assert.That(copy.Usage).IsEquivalentTo(agent.Usage);
        await Assert.That(copy.Skills).IsEquivalentTo(agent.Skills);
        await Assert.That(copy.Servers).IsEquivalentTo(agent.Servers);
        await Assert.That(copy.Models[0]).IsEqualTo(agent.Models[0] with { Efforts = copy.Models[0].Efforts });
        await Assert.That(copy.Models[0].Efforts).IsEquivalentTo(agent.Models[0].Efforts);
    }

    /// <summary>Only the scope travels to the executing node. A local provider route never does.</summary>
    /// <returns>The assertions.</returns>
    [Test]
    internal async Task SharedRoutesStayLocal()
    {
        var request = new RunRequest(Guid.NewGuid(), "id", "name", "model", "effort", PermissionLevel.Full, "folder", "rules", "task", string.Empty, Guid.NewGuid(), 1)
        {
            ToolProjectId = Guid.NewGuid(),
            SharedServers = new Dictionary<string, string> { ["files"] = "http://127.0.0.1/local-only" },
        };
        var received = WireCodec.ReadRequest(Encode(request, WireCodec.WriteRequest));
        await Assert.That(received.ToolProjectId).IsEqualTo(request.ToolProjectId);
        await Assert.That(received.SharedServers.Count).IsEqualTo(0);
    }

    /// <summary>What an older version sends lacks the newer values at the end, and is still understood.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OlderMessagesAreUnderstood()
    {
        var status = Encode(_status with { MaxAgents = 0 }, static (buffer, value) => WireCodec.WriteStatus(buffer, value));
        await Assert.That(WireCodec.ReadStatus(status.AsSpan(0, status.Length - NewDiskBytes - 1))).IsEqualTo(_status with { MaxAgents = 0 });
        await Assert.That(WireCodec.ReadStatus(status.AsSpan(0, status.Length - NewDiskBytes)).Disk).IsEqualTo(default);
        const int UsageAndHostedBytes = 2;
        var catalog = Encode(new[] { new AgentInstallation("i", AgentKind.Codex, "Codex", "1", string.Empty, [], default) { IsHosted = true } }, WireCodec.WriteCatalog);
        await Assert.That(WireCodec.ReadCatalog(catalog)[0].IsHosted).IsTrue();
        await Assert.That(WireCodec.ReadCatalog(catalog.AsSpan(0, catalog.Length - 1))[0].IsHosted).IsFalse();
        await Assert.That(WireCodec.ReadCatalog(catalog.AsSpan(0, catalog.Length - NewCatalogBytes - 1))[0].Account).IsEqualTo(AccountState.Unknown);
        await Assert.That(WireCodec.ReadCatalog(catalog.AsSpan(0, catalog.Length - NewCatalogBytes))[0].NewVersion).IsEmpty();
        await Assert.That(WireCodec.ReadCatalog(catalog.AsSpan(0, catalog.Length - UsageAndHostedBytes))[0].Usage).IsEmpty();
        var runs = Encode(new[] { new RunSummary(Guid.NewGuid(), IsTask: true, Guid.NewGuid(), 1, RunPhase.Running, "go") }, WireCodec.WriteRuns);
        await Assert.That(WireCodec.ReadRuns(runs.AsSpan(0, runs.Length - BranchBytes - NewRunBytes - NewTaskBytes))[0].Project).IsNull();
        await Assert.That(WireCodec.ReadRuns(runs.AsSpan(0, runs.Length - BranchBytes - NewTaskBytes))[0].OrderId).IsEqualTo(Guid.Empty);
    }

    /// <summary>A message that is cut short is reported as invalid, never as another failure.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DamagedMessagesAreRejected()
    {
        var bytes = Encode(new[] { new RunSummary(Guid.NewGuid(), IsTask: false, Guid.NewGuid(), 1, RunPhase.Running, "go") }, WireCodec.WriteRuns);
        for (var length = 0; length < bytes.Length; length++)
        {
            if (length == bytes.Length - BranchBytes || length == bytes.Length - BranchBytes - NewTaskBytes || length == bytes.Length - BranchBytes - NewTaskBytes - NewRunBytes)
            {
                // This is what older versions send.
                continue;
            }

            await Assert.That(() => WireCodec.ReadRuns(bytes.AsSpan(0, length))).Throws<InvalidDataException>();
        }

        await Assert.That(static () => WireCodec.ReadRuns([0xFF, 0xFF, 0xFF, 0xFF, 0x0F])).Throws<InvalidDataException>();
    }

    /// <summary>A message larger than allowed is refused before it is read.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LargeMessagesAreRefused()
    {
        await using var stream = new MemoryStream([0xFF, 0xFF, 0xFF, 0x7F, 1]);
        using var reader = new FrameReader(stream);
        await Assert.That(async () => await reader.ReadAsync(CancellationToken.None)).Throws<InvalidDataException>();
    }

    /// <summary>Tickets survive a round trip.</summary>
    /// <param name="hosts">The addresses, separated by spaces.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("build-server")]
    [Arguments("192.168.1.20")]
    [Arguments("fe80::1")]
    [Arguments("192.168.1.20 build-server build-server.local")]
    [Arguments("192.168.1.20 fe80::1")]
    [Arguments("fe80::1 build-server")]
    internal async Task TicketsRoundTrip(string hosts)
    {
        var ticket = PairingTicket.Create(hosts.Split(' '), Port, new('A', FingerprintLength));
        await Assert.That(PairingTicket.TryParse($"  {ticket}\n", out var copy)).IsTrue();
        await Assert.That(copy).IsEqualTo(ticket);
        await Assert.That(copy!.Hosts).IsEquivalentTo(hosts.Split(' '), TUnit.Assertions.Enums.CollectionOrdering.Matching);

        // A master that only knows one address takes everything before the port for it.
        await Assert.That(ticket.ToString()).StartsWith($"agentgrid://{(copy.Host.Contains(':') ? $"[{copy.Host}]" : copy.Host)}:{Port}#");
    }

    /// <summary>Text that is not a ticket is refused.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("")]
    [Arguments("https://example.com#a.b")]
    [Arguments("agentgrid://host")]
    [Arguments("agentgrid://#a.b")]
    [Arguments("agentgrid://one#a,,two.b")]
    [Arguments("agentgrid://one,two#a.b")]
    [Arguments("agentgrid://one#a,.b")]
    [Arguments("agentgrid://host:99999#a.b")]
    [Arguments("agentgrid://host:5000#a.")]
    internal async Task WrongTicketsAreRefused(string text) => await Assert.That(PairingTicket.TryParse(text, out _)).IsFalse();

    /// <summary>Encodes a message's payload.</summary>
    /// <typeparam name="T">The kind of message.</typeparam>
    /// <param name="value">The message.</param>
    /// <param name="write">Writes it.</param>
    /// <returns>The payload.</returns>
    private static byte[] Encode<T>(T value, Action<FrameBuffer, T> write)
    {
        using var buffer = new FrameBuffer();
        write(buffer, value);
        return buffer.WrittenSpan.ToArray();
    }
}
