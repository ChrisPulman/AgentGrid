// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace AgentGrid.Core.Security;

/// <summary>Creates and checks the secrets used between masters and nodes.</summary>
internal static class Secrets
{
    /// <summary>The random bytes in a token.</summary>
    private const int TokenSize = 32;

    /// <summary>The random bytes in a pairing code.</summary>
    private const int CodeSize = 12;

    /// <summary>Hex characters displayed when comparing device registrations.</summary>
    private const int DeviceCharacters = 12;

    /// <summary>Creates a long-lived token.</summary>
    /// <returns>The token.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string CreateToken() => Create(TokenSize);

    /// <summary>Creates a one-time pairing code.</summary>
    /// <returns>The code.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string CreateCode() => Create(CodeSize);

    /// <summary>Hashes a secret so that it can be stored. The secrets are random, so a plain hash is enough.</summary>
    /// <param name="secret">The secret.</param>
    /// <returns>The hash.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    /// <summary>Derives a display-only identifier separate from the stored credential hash.</summary>
    /// <param name="hash">Stored token hash.</param>
    /// <returns>A short identifier for owner and client to compare.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string DeviceId(string hash) => Hash(hash)[..DeviceCharacters];

    /// <summary>Checks the format of an opaque display identifier issued at pairing.</summary>
    /// <param name="value">Device field from a notification.</param>
    /// <returns>Whether the field matches the format produced by <see cref="DeviceId"/>.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsDeviceId(string? value) => value is { Length: DeviceCharacters } && !value.AsSpan().ContainsAnyExcept("0123456789ABCDEF".AsSpan());

    /// <summary>Compares two hashes in constant time.</summary>
    /// <param name="left">The first hash.</param>
    /// <param name="right">The second hash.</param>
    /// <returns>Whether they are equal.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool AreEqual(string left, string right) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(left), Encoding.UTF8.GetBytes(right));

    /// <summary>Creates URL-safe random text.</summary>
    /// <param name="size">The number of random bytes.</param>
    /// <returns>The text.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Create(int size) => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(size));
}
