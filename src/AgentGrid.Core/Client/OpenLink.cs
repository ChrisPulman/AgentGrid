// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Security;
using System.Net.Sockets;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Owns the resources of one authenticated connection.</summary>
/// <param name="client">The socket.</param>
/// <param name="stream">The encrypted stream.</param>
/// <param name="reader">The frame reader.</param>
/// <param name="acceptance">The node's answer.</param>
internal sealed class OpenLink(
    TcpClient client,
    SslStream stream,
    FrameReader reader,
    Acceptance acceptance) : IAsyncDisposable
{
    /// <summary>Gets the node's answer.</summary>
    public Acceptance Acceptance => acceptance;

    /// <summary>Gets the frame reader.</summary>
    public FrameReader Reader => reader;

    /// <summary>Gets the frame sender.</summary>
    public FrameSender Sender { get; } = new(stream);

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await stream.DisposeAsync().ConfigureAwait(false);
        client.Dispose();
        Sender.Dispose();
        reader.Dispose();
    }
}
