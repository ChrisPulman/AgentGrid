// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using AgentGrid.Core.Client;
using AgentGrid.Engine.Previews;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks authorization without relying on the Master UI or its periodic refresh.</summary>
internal sealed class PreviewClientTests
{
    /// <summary>Rejects incorrect credentials, unrelated workspaces and direct requests for the control channel.</summary>
    /// <returns>The authenticated exchange.</returns>
    [Test]
    internal async Task NodeEnforcesScope()
    {
        using var workspace = new TestFolder();
        using var other = new TestFolder();
        await using var node = new TestNode();
        using var service = new TcpListener(IPAddress.Loopback, 0);
        service.Start();
        var port = ((IPEndPoint)service.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var token = timeout.Token;
        var endpoint = node.Endpoint;
        PreviewGrants.Set(node.Folder, workspace.Path, string.Empty, port, true);
        PreviewGrants.Set(node.Folder, workspace.Path, string.Empty, endpoint.Port, true);
        var wrong = endpoint with { Token = AgentGrid.Core.Security.Secrets.CreateToken() };
        await Assert.That(() => PreviewClient.ListAsync(wrong, workspace.Path, token)).Throws<IOException>();
        await Assert.That(await PreviewClient.ListAsync(endpoint, other.Path, token)).IsEmpty();
        await Assert.That(await PreviewClient.ListAsync(endpoint, workspace.Path, token)).IsEquivalentTo(new[] { port });
        await Assert.That(() => PreviewClient.ForwardAsync(endpoint, other.Path, port, Stream.Null, token)).Throws<IOException>();
        await Assert.That(() => PreviewClient.ForwardAsync(endpoint, workspace.Path, endpoint.Port, Stream.Null, token)).Throws<IOException>();
        await Assert.That(service.Pending()).IsFalse();
    }
}
