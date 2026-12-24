// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;

namespace AgentGrid.Core.Wire;

/// <summary>Exchanges the first message of each side. It is sent plain and read to the byte, because everything after it is compressed.</summary>
internal static class Handshake
{
    /// <summary>Sends a message.</summary>
    /// <typeparam name="TState">The type of the content.</typeparam>
    /// <param name="stream">The encrypted stream.</param>
    /// <param name="kind">The message kind.</param>
    /// <param name="state">The content.</param>
    /// <param name="write">Writes the content.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    /// <returns>A task that ends when the message is sent.</returns>
    internal static async Task SendAsync<TState>(Stream stream, MessageKind kind, TState state, Action<FrameBuffer, TState> write, CancellationToken cancellationToken)
    {
        using var buffer = new FrameBuffer();
        var start = buffer.BeginFrame(kind);
        write(buffer, state);
        buffer.EndFrame(start);
        await stream.WriteAsync(buffer.Written, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a message.</summary>
    /// <param name="stream">The encrypted stream.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The kind and the content. The kind is <see cref="MessageKind.None"/> when the peer closed the stream.</returns>
    /// <exception cref="InvalidDataException">The message is larger than allowed.</exception>
    internal static async Task<(MessageKind Kind, byte[] Payload)> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[ProtocolLimits.HeaderSize];
        if (await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false) < header.Length)
        {
            return (MessageKind.None, []);
        }

        var size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if ((uint)size > ProtocolLimits.MaxGreeting)
        {
            throw new InvalidDataException("The peer sent a greeting that is too large.");
        }

        var payload = new byte[size];
        await stream.ReadExactlyAsync(payload, cancellationToken).ConfigureAwait(false);
        return ((MessageKind)header[^1], payload);
    }
}
