// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Text;

namespace AgentGrid.Core.Client;

/// <summary>Frames bounded strings without accepting malformed UTF-8.</summary>
internal static class McpPipeFrame
{
    /// <summary>Maximum argument or response size.</summary>
    internal const int MaximumBytes = 256 * 1024;

    /// <summary>Maximum credential size.</summary>
    internal const int MaximumToken = 512;

    /// <summary>Maximum tool name size.</summary>
    internal const int MaximumTool = 128;

    /// <summary>Deadline for one accepted connection.</summary>
    internal static readonly TimeSpan Deadline = TimeSpan.FromSeconds(15);

    /// <summary>Strict UTF-8 encoding shared by both ends.</summary>
    private static readonly UTF8Encoding _utf8 = new(false, true);

    /// <summary>Recognizes failures that can be reported without exposing request values.</summary>
    /// <param name="error">Exchange failure.</param>
    /// <returns>Whether it is a transport or framing failure.</returns>
    internal static bool IsTransport(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or DecoderFallbackException or EncoderFallbackException;

    /// <summary>Rejects names containing pipe path syntax.</summary>
    /// <param name="name">Random endpoint name.</param>
    /// <exception cref="ArgumentException">The name is invalid.</exception>
    internal static void RequireName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        const int maximum = 80;
        if (name.Length > maximum)
        {
            throw new ArgumentException("Invalid MCP endpoint name.", nameof(name));
        }

        foreach (var character in name)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_'))
            {
                throw new ArgumentException("Invalid MCP endpoint name.", nameof(name));
            }
        }
    }

    /// <summary>Writes one length-prefixed UTF-8 value.</summary>
    /// <param name="pipe">Duplex stream.</param>
    /// <param name="value">Text.</param>
    /// <param name="maximum">Maximum encoded size.</param>
    /// <param name="token">Connection deadline.</param>
    /// <returns>The write.</returns>
    /// <exception cref="InvalidDataException">The value is too large.</exception>
    internal static async Task WriteAsync(Stream pipe, string value, int maximum, CancellationToken token)
    {
        var length = _utf8.GetByteCount(value);
        if (length > maximum)
        {
            throw new InvalidDataException("MCP message exceeds its limit.");
        }

        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, length);
        await pipe.WriteAsync(header, token).ConfigureAwait(false);
        await pipe.WriteAsync(_utf8.GetBytes(value), token).ConfigureAwait(false);
    }

    /// <summary>Reads one validated length-prefixed value.</summary>
    /// <param name="pipe">Duplex stream.</param>
    /// <param name="maximum">Maximum encoded size.</param>
    /// <param name="token">Connection deadline.</param>
    /// <returns>The decoded string.</returns>
    /// <exception cref="InvalidDataException">The frame is malformed.</exception>
    internal static async Task<string> ReadAsync(Stream pipe, int maximum, CancellationToken token)
    {
        var header = new byte[sizeof(int)];
        await pipe.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length < 0 || length > maximum)
        {
            throw new InvalidDataException("Invalid MCP message length.");
        }

        var bytes = new byte[length];
        await pipe.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return _utf8.GetString(bytes);
    }
}
