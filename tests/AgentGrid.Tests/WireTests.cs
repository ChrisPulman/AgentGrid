// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;

namespace AgentGrid.Tests;

/// <summary>Tests the wire format.</summary>
internal sealed class WireTests
{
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
        };
        var agent = new AgentInstallation("i", AgentKind.Codex, "Codex", "1", string.Empty, [new("m", "M", "d", IsDefault: true, ["low", "high"])], DateTimeOffset.UnixEpoch.AddDays(1))
        {
            Skills = [new("paint", "Paints")],
            Servers = ["files"],
            Account = AccountState.NoCredits,
        };

        var received = WireCodec.ReadRequest(Encode(request, WireCodec.WriteRequest));
        await Assert.That(received).IsEqualTo(request with { Attachments = received.Attachments, Files = received.Files });
        await Assert.That(received.Attachments).IsEquivalentTo(request.Attachments);
        await Assert.That(WireCodec.ReadStatus(Encode(_status, static (buffer, value) => WireCodec.WriteStatus(buffer, value)))).IsEqualTo(_status);
        await Assert.That(WireCodec.ReadLimits(Encode(_limits, WireCodec.WriteLimits))).IsEqualTo(_limits);
        var run = new RunSummary(request.RunId, IsTask: true, Guid.NewGuid(), 1, RunPhase.Running, "go");
        await Assert.That(WireCodec.ReadRuns(Encode(new[] { run }, WireCodec.WriteRuns))[0]).IsEqualTo(run);
        var copy = WireCodec.ReadCatalog(Encode(new[] { agent }, WireCodec.WriteCatalog))[0];
        await Assert.That(copy).IsEqualTo(agent with { Models = copy.Models, Skills = copy.Skills, Servers = copy.Servers });
        await Assert.That(copy.Skills).IsEquivalentTo(agent.Skills);
        await Assert.That(copy.Servers).IsEquivalentTo(agent.Servers);
        await Assert.That(copy.Models[0].Efforts).IsEquivalentTo(agent.Models[0].Efforts);
    }

    /// <summary>What an older version sends lacks the newer values at the end, and is still understood.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OlderMessagesAreUnderstood()
    {
        var status = Encode(_status with { MaxAgents = 0 }, static (buffer, value) => WireCodec.WriteStatus(buffer, value));
        await Assert.That(WireCodec.ReadStatus(status.AsSpan(0, status.Length - 1))).IsEqualTo(_status with { MaxAgents = 0 });
        var catalog = Encode(new[] { new AgentInstallation("i", AgentKind.Codex, "Codex", "1", string.Empty, [], default) }, WireCodec.WriteCatalog);
        await Assert.That(WireCodec.ReadCatalog(catalog.AsSpan(0, catalog.Length - 1))[0].Account).IsEqualTo(AccountState.Unknown);
    }

    /// <summary>A message that is cut short is reported as invalid, never as another failure.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DamagedMessagesAreRejected()
    {
        var bytes = Encode(new[] { new RunSummary(Guid.NewGuid(), IsTask: false, Guid.NewGuid(), 1, RunPhase.Running, "go") }, WireCodec.WriteRuns);
        for (var length = 0; length < bytes.Length; length++)
        {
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
