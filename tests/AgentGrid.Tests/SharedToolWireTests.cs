// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.SharedTools;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises paired, bounded one-shot shared-tool registry exchanges.</summary>
internal sealed class SharedToolWireTests
{
    /// <summary>A paired and approved Master receives an empty project inventory.</summary>
    /// <returns>The registry exchange.</returns>
    [Test]
    internal async Task ListsApprovedProject()
    {
        await using var node = new TestNode();
        SharedToolManager.Consent.Set(node.Folder, string.Empty, true);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var reply = await SharedToolClient.SendAsync(node.Endpoint, ListRequest(), deadline.Token);
        await Assert.That(reply.Success).IsTrue();
        await Assert.That(reply.Items.Length).IsEqualTo(0);
    }

    /// <summary>Pairing remains required even when owner consent exists.</summary>
    /// <returns>The rejected authentication.</returns>
    [Test]
    internal async Task RejectsUnpairedMaster()
    {
        await using var node = new TestNode();
        SharedToolManager.Consent.Set(node.Folder, string.Empty, true);
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var endpoint = node.Endpoint with { Token = Secrets.CreateToken() };
        await Assert.That(() => SharedToolClient.SendAsync(endpoint, ListRequest(), deadline.Token)).Throws<IOException>();
    }

    /// <summary>Pairing alone does not authorize registry access.</summary>
    /// <returns>The refused operation.</returns>
    [Test]
    internal async Task RequiresOwnerConsent()
    {
        await using var node = new TestNode();
        using var deadline = new CancellationTokenSource(Wait.Patience);
        var reply = await SharedToolClient.SendAsync(node.Endpoint, ListRequest(), deadline.Token);
        await Assert.That(reply.Success).IsFalse();
        await Assert.That(reply.Items.Length).IsEqualTo(0);
    }

    /// <summary>Oversized bodies are rejected before any body allocation or read.</summary>
    /// <returns>The bounded framing assertion.</returns>
    [Test]
    internal async Task RejectsOversizedFrame()
    {
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, SharedToolClient.MaximumBytes + 1);
        await using var stream = new MemoryStream(header);
        await Assert.That(() => McpPipeFrame.ReadAsync(stream, SharedToolClient.MaximumBytes, CancellationToken.None)).Throws<InvalidDataException>();
    }

    /// <summary>Creates an inventory request with no tool definition.</summary>
    /// <returns>The isolated project inventory request.</returns>
    private static SharedToolRequest ListRequest() =>
        new(Guid.NewGuid(), "list", new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, [], Guid.Empty), Guid.Empty);
}
