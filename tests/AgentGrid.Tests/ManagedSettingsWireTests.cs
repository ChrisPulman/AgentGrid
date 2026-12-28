// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Managed;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises paired, bounded, read-only managed-settings exchanges.</summary>
internal sealed class ManagedSettingsWireTests
{
    /// <summary>The local paired Master can inspect effective defaults.</summary>
    /// <returns>The authenticated inspection.</returns>
    [Test]
    internal async Task ReadsLocalDefaults()
    {
        await using var node = new TestNode();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var report = await ManagedSettingsClient.ReadAsync(node.Endpoint, Guid.Empty, string.Empty, deadline.Token);
        await Assert.That(report.Success).IsTrue();
        await Assert.That(report.Settings.Length).IsGreaterThan(0);
    }

    /// <summary>A named paired Master can inspect effective defaults.</summary>
    /// <returns>The named authenticated inspection.</returns>
    [Test]
    internal async Task ReadsNamedMasterDefaults()
    {
        await using var node = new TestNode();
        var token = Secrets.CreateToken();
        node.Store.SaveMasters([new("Settings reader", Secrets.Hash(token), DateTimeOffset.UnixEpoch)]);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var report = await ManagedSettingsClient.ReadAsync(node.Endpoint with { Token = token }, Guid.Empty, string.Empty, deadline.Token);
        await Assert.That(report.Success).IsTrue();
        await Assert.That(report.Settings.Length).IsGreaterThan(0);
    }

    /// <summary>Unknown credentials cannot use the dedicated inspection protocol.</summary>
    /// <returns>The rejected authentication.</returns>
    [Test]
    internal async Task RejectsUnpairedMaster()
    {
        await using var node = new TestNode();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var endpoint = node.Endpoint with { Token = Secrets.CreateToken() };
        await Assert.That(() => ManagedSettingsClient.ReadAsync(endpoint, Guid.Empty, string.Empty, deadline.Token)).Throws<IOException>();
    }

    /// <summary>Removing a paired Master invalidates an already authenticated identity.</summary>
    /// <returns>The refused inspection.</returns>
    [Test]
    internal async Task RejectsRevokedMaster()
    {
        await using var node = new TestNode();
        var hash = Secrets.Hash(Secrets.CreateToken());
        node.Store.SaveMasters([new("Revoked reader", hash, DateTimeOffset.UnixEpoch)]);
        node.Store.SaveMasters([]);
        var request = JsonSerializer.Serialize(new(Guid.Empty, string.Empty), ManagedSettingsJsonContext.Default.ManagedSettingsRequest);
        var report = await ExchangeAsync(node.Folder, hash, request);
        await Assert.That(report.Success).IsFalse();
        await Assert.That(report.Settings.Length).IsEqualTo(0);
        await Assert.That(report.Sources.Length).IsEqualTo(0);
    }

    /// <summary>Malformed and null request bodies produce generic failures.</summary>
    /// <param name="json">Invalid encoded request.</param>
    /// <returns>The bounded failure reply.</returns>
    [Test]
    [Arguments("{")]
    [Arguments("null")]
    internal async Task RejectsMalformedRequest(string json)
    {
        using var folder = new TestFolder();
        var report = await ExchangeAsync(folder.Path, string.Empty, json);
        await Assert.That(report.Success).IsFalse();
        await Assert.That(report.Settings.Length).IsEqualTo(0);
        await Assert.That(report.Sources.Length).IsEqualTo(0);
        await Assert.That(report.Status.Contains(folder.Path, StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Oversized request headers are rejected without allocating the claimed body.</summary>
    /// <returns>The bounded framing assertion.</returns>
    [Test]
    internal async Task RejectsOversizedFrame()
    {
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, ManagedSettingsClient.MaximumBytes + 1);
        await using var stream = new MemoryStream(header);
        await Assert.That(() => McpPipeFrame.ReadAsync(stream, ManagedSettingsClient.MaximumBytes, CancellationToken.None)).Throws<InvalidDataException>();
    }

    /// <summary>Runs one server operation against an in-memory request and reads its appended reply.</summary>
    /// <param name="node">Isolated profile.</param>
    /// <param name="hash">Previously authenticated identity.</param>
    /// <param name="json">Encoded request.</param>
    /// <returns>The decoded server report.</returns>
    private static async Task<ManagedReport> ExchangeAsync(string node, string hash, string json)
    {
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var stream = new MemoryStream();
        await McpPipeFrame.WriteAsync(stream, json, ManagedSettingsClient.MaximumBytes, deadline.Token);
        var offset = stream.Position;
        stream.Position = 0;
        await ManagedSettingsWire.RunAsync(node, hash, stream, deadline);
        stream.Position = offset;
        var response = await McpPipeFrame.ReadAsync(stream, ManagedSettingsClient.MaximumBytes, deadline.Token);
        return JsonSerializer.Deserialize(response, ManagedSettingsJsonContext.Default.ManagedReport)!;
    }
}
