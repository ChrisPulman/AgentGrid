// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Engine.Credentials;

/// <summary>Validates bounded reference metadata.</summary>
internal sealed partial class SecretRegistry
{
    /// <summary>Reserved environment key prefix.</summary>
    private const string Prefix = "AGENTGRID_SECRET_";

    /// <summary>Environment key length limit.</summary>
    private const int MaximumName = 128;

    /// <summary>Opaque reference length limit.</summary>
    private const int MaximumReference = 1024;

    /// <summary>Serialized metadata fields.</summary>
    private const int FieldCount = 4;

    /// <summary>Checks reference metadata without resolving provider input.</summary>
    /// <param name="grant">Owner-approved reference.</param>
    /// <exception cref="ArgumentException">The provider or reference is invalid.</exception>
    private static void Validate(SecretGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        ValidateName(grant.Name);
        if (grant.Source is not ("keychain" or "aws" or "op") || string.IsNullOrWhiteSpace(grant.Reference) || grant.Reference.Length > MaximumReference)
        {
            throw new ArgumentException("Select a supported provider and bounded reference.", nameof(grant));
        }

        foreach (var character in grant.Reference)
        {
            if (char.IsControl(character))
            {
                throw new ArgumentException("References cannot contain control characters.", nameof(grant));
            }
        }
    }

    /// <summary>Accepts only explicitly reserved uppercase environment names.</summary>
    /// <param name="name">Environment key.</param>
    /// <exception cref="ArgumentException">The name is outside the reserved uppercase namespace.</exception>
    private static void ValidateName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!name.StartsWith(Prefix, StringComparison.Ordinal) || name.Length <= Prefix.Length || name.Length > MaximumName)
        {
            throw new ArgumentException("Use an AGENTGRID_SECRET_ environment key.", nameof(name));
        }

        foreach (var character in name)
        {
            if (character is not (>= 'A' and <= 'Z' or >= '0' and <= '9' or '_'))
            {
                throw new ArgumentException("Credential keys must be uppercase environment names.", nameof(name));
            }
        }
    }

    /// <summary>Reads a bounded inventory and rejects duplicate or malformed records.</summary>
    /// <param name="path">Private metadata file.</param>
    /// <returns>Validated references including expired entries.</returns>
    /// <exception cref="IOException">The inventory is oversized or has an invalid version.</exception>
    private static SecretGrant[] Read(string path)
    {
        PreviewGrants.CheckFile(path);
        if (!File.Exists(path))
        {
            return [];
        }

        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > MaximumBytes)
        {
            throw new IOException("Credential inventory is oversized.");
        }

        using var reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        if (reader.ReadLine() != "1")
        {
            throw new IOException("Credential inventory version is invalid.");
        }

        return ReadEntries(reader);
    }

    /// <summary>Checks each serialized inventory entry.</summary>
    /// <param name="reader">Version-checked input.</param>
    /// <returns>Unique grants.</returns>
    /// <exception cref="IOException">An entry is malformed, duplicated or exceeds the inventory limit.</exception>
    private static SecretGrant[] ReadEntries(StreamReader reader)
    {
        var grants = new List<SecretGrant>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var fields = line.Split('\t');
            if (fields.Length != FieldCount || !DateTimeOffset.TryParseExact(fields[^1], "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expires))
            {
                throw new IOException("Credential inventory entry is invalid.");
            }

            var grant = new SecretGrant(fields[0], fields[1], Encoding.UTF8.GetString(Convert.FromBase64String(fields[2])), expires);
            Validate(grant);
            if (!names.Add(grant.Name) || grants.Count >= MaximumGrants)
            {
                throw new IOException("Credential inventory contains duplicate or excess entries.");
            }

            grants.Add(grant);
        }

        return [.. grants];
    }
}
