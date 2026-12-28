// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace AgentGrid.Core.Mobile;

/// <summary>One length-delimited JSON exchange per authenticated TLS connection.</summary>
internal static class MobileFrames
{
    /// <summary>Maximum request size.</summary>
    internal const int RequestLimit = 128 * 1024;

    /// <summary>Maximum reply size including escaped text.</summary>
    internal const int ReplyLimit = 4 * 1024 * 1024;

    /// <summary>Reads a bounded frame.</summary>
    /// <typeparam name="T">Message type.</typeparam>
    /// <param name="stream">Encrypted transport.</param>
    /// <param name="type">Serializer metadata.</param>
    /// <param name="limit">Maximum size.</param>
    /// <param name="token">Connection deadline.</param>
    /// <returns>Decoded message.</returns>
    /// <exception cref="InvalidDataException">Missing or oversized message.</exception>
    internal static async Task<T> ReadAsync<T>(Stream stream, JsonTypeInfo<T> type, int limit, CancellationToken token)
    {
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var size = BinaryPrimitives.ReadInt32BigEndian(header);
        if (size <= 0 || size > limit)
        {
            throw new InvalidDataException("Invalid mobile frame size.");
        }

        var bytes = new byte[size];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, type) ?? throw new InvalidDataException("Missing mobile message.");
    }

    /// <summary>Writes one complete message.</summary>
    /// <typeparam name="T">Message type.</typeparam>
    /// <param name="stream">Encrypted transport.</param>
    /// <param name="message">Outgoing message.</param>
    /// <param name="type">Serializer metadata.</param>
    /// <param name="limit">Maximum size.</param>
    /// <param name="token">Connection deadline.</param>
    /// <returns>Completion of the write.</returns>
    /// <exception cref="InvalidDataException">Oversized message.</exception>
    internal static async Task WriteAsync<T>(Stream stream, T message, JsonTypeInfo<T> type, int limit, CancellationToken token)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message, type);
        if (bytes.Length > limit)
        {
            throw new InvalidDataException("The message exceeds the mobile transfer limit.");
        }

        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(header, bytes.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }
}
