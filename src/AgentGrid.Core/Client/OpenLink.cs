// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Owns the resources of one authenticated connection.</summary>
/// <param name="channel">The encrypted connection.</param>
/// <param name="acceptance">The node's answer.</param>
internal sealed class OpenLink(
    SecureChannel channel,
    Acceptance acceptance) : IAsyncDisposable
{
    /// <summary>Gets the node's answer.</summary>
    public Acceptance Acceptance => acceptance;

    /// <summary>Gets the address that worked.</summary>
    public string Host => channel.Host;

    /// <summary>Gets a value indicating whether this connection uses the configured relay.</summary>
    public bool Relayed => channel.Relayed;

    /// <summary>Gets the frame reader. The connection ends when nothing arrives for too long.</summary>
    public FrameReader Reader { get; } = new(channel.Stream);

    /// <summary>Gets the frame sender.</summary>
    public FrameSender Sender { get; } = new(channel.Stream);

    /// <summary>Gets what ends the connection.</summary>
    public CancellationTokenSource Ending { get; } = new();

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await channel.DisposeAsync().ConfigureAwait(false);
        Sender.Dispose();
        Reader.Dispose();
        Ending.Dispose();
    }
}
