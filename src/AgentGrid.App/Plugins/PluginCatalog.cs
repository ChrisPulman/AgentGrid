// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AgentGrid.App.Plugins;

/// <summary>A locally curated plugin identity and immutable source pin.</summary>
/// <param name="Id">The stable plugin identifier.</param>
/// <param name="Author">The trusted publisher identity.</param>
/// <param name="Url">The HTTPS repository URL.</param>
/// <param name="Commit">The full Git commit identifier.</param>
/// <param name="Sha256">The expected UTF-8 manifest digest.</param>
internal sealed partial record PluginCatalog(string Id, string Author, string Url, string Commit, string Sha256)
{
    /// <summary>The maximum catalog size in UTF-8 bytes.</summary>
    private const int MaximumBytes = 262_144;

    /// <summary>The maximum number of curated entries.</summary>
    private const int MaximumEntries = 256;

    /// <summary>The maximum JSON nesting depth.</summary>
    private const int MaximumDepth = 4;

    /// <summary>The number of hexadecimal characters in a SHA-256 digest.</summary>
    private const int DigestLength = 64;

    /// <summary>Parses a bounded, strict private team catalog.</summary>
    /// <param name="json">The locally supplied catalog JSON array.</param>
    /// <returns>The validated source pins.</returns>
    /// <exception cref="InvalidDataException">The catalog is malformed or violates its limits.</exception>
    internal static PluginCatalog[] Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaximumBytes || Encoding.UTF8.GetByteCount(json) > MaximumBytes)
        {
            throw new InvalidDataException("A plugin catalog must contain at most 256 KiB of JSON.");
        }

        try
        {
            using var document = JsonDocument.Parse(json, new() { MaxDepth = MaximumDepth });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > MaximumEntries)
            {
                throw new InvalidDataException("A plugin catalog must be an array of at most 256 entries.");
            }

            List<PluginCatalog> entries = [];
            HashSet<string> identities = [with(StringComparer.OrdinalIgnoreCase)];
            foreach (var item in root.EnumerateArray())
            {
                var entry = ReadEntry(item);
                if (!identities.Add(entry.Id))
                {
                    throw new InvalidDataException("A plugin catalog repeats a plugin identifier.");
                }

                entries.Add(entry);
            }

            return [.. entries];
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The plugin catalog is not valid JSON within the supported limits.", error);
        }
    }

    /// <summary>Checks a manifest against this locally trusted identity and digest.</summary>
    /// <param name="json">The exact manifest text read from the pinned commit.</param>
    /// <param name="manifest">The parsed manifest.</param>
    /// <exception cref="InvalidDataException">The manifest identity or digest differs from the catalog.</exception>
    internal void Verify(string json, PluginManifest manifest)
    {
        if (manifest is null || json is null || json.Length > MaximumBytes || Encoding.UTF8.GetByteCount(json) > MaximumBytes
            || !string.Equals(Id, manifest.Id, StringComparison.Ordinal) || !string.Equals(Author, manifest.Author, StringComparison.Ordinal)
            || !IsHex(Sha256, DigestLength))
        {
            throw new InvalidDataException("The plugin manifest does not match its curated identity or limits.");
        }

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(json));
        if (!CryptographicOperations.FixedTimeEquals(digest, Convert.FromHexString(Sha256)))
        {
            throw new InvalidDataException("The plugin manifest digest does not match its curated source pin.");
        }
    }
}
