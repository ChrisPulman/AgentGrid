// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net.Security;
using System.Net.Sockets;

namespace AgentGrid.Core.Client;

/// <summary>Owns an encrypted connection to a host that has shown the right certificate.</summary>
/// <param name="client">The socket.</param>
/// <param name="stream">The encrypted stream.</param>
/// <param name="host">The address that worked.</param>
internal sealed class SecureChannel(TcpClient client, SslStream stream, string host) : IAsyncDisposable
{
    /// <summary>Gets what is read and written.</summary>
    public SslStream Stream => stream;

    /// <summary>Gets the name or number of the host that led to it.</summary>
    public string Host => host;

    /// <summary>Gets or sets a value indicating whether direct addresses failed and the configured relay was used.</summary>
    internal bool Relayed { get; set; }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await stream.DisposeAsync().ConfigureAwait(false);
        client.Dispose();
    }
}
