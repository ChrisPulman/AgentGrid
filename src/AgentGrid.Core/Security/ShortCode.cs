// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Buffers.Text;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace AgentGrid.Core.Security;

/// <summary>Turns a pairing code into a short one that a person can type. Neither side sends it: each proves that it knows the code, bound to the certificate of the host.</summary>
internal static class ShortCode
{
    /// <summary>What a code is made of. Letters that look like a number are left out.</summary>
    private const string Letters = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    /// <summary>The letters in a code.</summary>
    private const int Length = 8;

    /// <summary>The letters before the dash.</summary>
    private const int Half = Length / 2;

    /// <summary>The dash that makes a code easier to read.</summary>
    private const char Dash = '-';

    /// <summary>How much work each guess is. Somebody who stands between the computers would have ten minutes for more than 10^12 of them.</summary>
    private const int Rounds = 600_000;

    /// <summary>The same letters, prepared for a search.</summary>
    private static readonly SearchValues<char> _allowed = SearchValues.Create(Letters);

    /// <summary>Creates the short code that belongs to a pairing code. It says nothing about the pairing code.</summary>
    /// <param name="code">The pairing code.</param>
    /// <returns>The short code.</returns>
    internal static string From(string code)
    {
        var random = HMACSHA256.HashData(Encoding.UTF8.GetBytes(code), "short"u8);
        return string.Create(Length + 1, random, static (letters, bytes) =>
        {
            for (var index = 0; index < Length; index++)
            {
                letters[index < Half ? index : index + 1] = Letters[bytes[index] % Letters.Length];
            }

            letters[Half] = Dash;
        });
    }

    /// <summary>Reads what a person typed.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The short code, or an empty string when it is none.</returns>
    internal static string Read(string text)
    {
        var letters = text.Replace(Dash.ToString(), string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        return letters.Length == Length && !letters.AsSpan().ContainsAnyExcept(_allowed) ? letters.Insert(Half, Dash.ToString()) : string.Empty;
    }

    /// <summary>Computes how each side proves that it knows a code. A proof is worth nothing to a computer with another certificate.</summary>
    /// <param name="shortCode">The short code.</param>
    /// <param name="fingerprint">The certificate of the host.</param>
    /// <returns>The proof of the master and the one of the host.</returns>
    internal static (string Master, string Host) Prove(string shortCode, string fingerprint)
    {
        var key = Rfc2898DeriveBytes.Pbkdf2(shortCode, Encoding.UTF8.GetBytes(fingerprint), Rounds, HashAlgorithmName.SHA256, SHA256.HashSizeInBytes);
        return (Sign(key, "master"u8), Sign(key, "host"u8));
    }

    /// <summary>Computes the proof of one side.</summary>
    /// <param name="key">What both sides know.</param>
    /// <param name="side">The side.</param>
    /// <returns>The proof.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string Sign(byte[] key, ReadOnlySpan<byte> side) => Base64Url.EncodeToString(HMACSHA256.HashData(key, side));
}
