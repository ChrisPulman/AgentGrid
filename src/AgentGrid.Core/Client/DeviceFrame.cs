// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Binary;
using System.Globalization;

namespace AgentGrid.Core.Client;

/// <summary>Bounds and validates the test-device protocol.</summary>
internal static class DeviceFrame
{
    /// <summary>Largest PNG accepted from a driver.</summary>
    internal const int Maximum = 12 * 1024 * 1024;

    /// <summary>Largest command encoding.</summary>
    internal const int MaximumCommand = 128;

    /// <summary>Signature specified by the PNG format.</summary>
    private static readonly byte[] _pngHeader = Convert.FromHexString("89504E470D0A1A0A");

    /// <summary>Checks the small fixed command vocabulary.</summary>
    /// <param name="command">Requested operation.</param>
    /// <returns>Whether the request is allowed.</returns>
    internal static bool Allows(string command)
    {
        if (command is "frame" or "portrait" or "landscape" || IsAndroidAction(command))
        {
            return true;
        }

        var parts = command.Split(' ');
        const int tapLength = 3;
        const int swipeLength = 5;
        var count = parts[0] switch { "tap" => tapLength, "swipe" => swipeLength, _ => 0 };
        return HasCoordinates(parts, count);
    }

    /// <summary>Checks the fixed Android-only navigation and hold commands.</summary>
    /// <param name="command">Requested operation.</param>
    /// <returns>Whether the request is a valid Android-only action.</returns>
    internal static bool IsAndroidAction(string command)
    {
        if (command is "back" or "home" or "recents")
        {
            return true;
        }

        var parts = command.Split(' ');
        const int holdLength = 3;
        return parts[0] == "hold" && HasCoordinates(parts, holdLength);
    }

    /// <summary>Checks a PNG's signature and bounded size.</summary>
    /// <param name="bytes">Driver output.</param>
    /// <returns>Whether this is an accepted frame.</returns>
    internal static bool IsPng(byte[] bytes) => bytes.Length >= _pngHeader.Length && bytes.Length <= Maximum && bytes.AsSpan(0, _pngHeader.Length).SequenceEqual(_pngHeader);

    /// <summary>Writes one binary reply.</summary>
    /// <param name="stream">Authenticated connection.</param>
    /// <param name="bytes">Reply.</param>
    /// <param name="token">Session lifetime.</param>
    /// <returns>The write.</returns>
    /// <exception cref="InvalidDataException">The reply exceeds the limit.</exception>
    internal static async Task WriteAsync(Stream stream, byte[] bytes, CancellationToken token)
    {
        if (bytes.Length > Maximum)
        {
            throw new InvalidDataException("Device frame is too large.");
        }

        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
    }

    /// <summary>Reads one bounded binary reply.</summary>
    /// <param name="stream">Authenticated connection.</param>
    /// <param name="token">Session lifetime.</param>
    /// <returns>The reply.</returns>
    /// <exception cref="InvalidDataException">The length is invalid.</exception>
    internal static async Task<byte[]> ReadAsync(Stream stream, CancellationToken token)
    {
        Memory<byte> header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var size = BinaryPrimitives.ReadInt32LittleEndian(header.Span);
        if (size is < 0 or > Maximum)
        {
            throw new InvalidDataException("Invalid device frame length.");
        }

        var bytes = new byte[size];
        await stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
        return bytes;
    }

    /// <summary>Validates the exact coordinate count and range.</summary>
    /// <param name="parts">Command and its arguments.</param>
    /// <param name="count">Expected number of fields.</param>
    /// <returns>Whether the coordinates are valid.</returns>
    private static bool HasCoordinates(string[] parts, int count)
    {
        if (parts.Length != count)
        {
            return false;
        }

        const int maximumCoordinate = 100_000;
        for (var index = 1; index < parts.Length; index++)
        {
            if (!int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value > maximumCoordinate)
            {
                return false;
            }
        }

        return true;
    }
}
