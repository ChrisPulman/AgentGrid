// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;

namespace AgentGrid.App.Services;

/// <summary>Persists reviewed terminal profiles in the private Master directory.</summary>
internal sealed class CliProfileStore
{
    /// <summary>Maximum profile count.</summary>
    private const int MaximumProfiles = 32;

    /// <summary>Maximum profile name length.</summary>
    private const int MaximumName = 80;

    /// <summary>Maximum path or argument length.</summary>
    private const int MaximumText = 4096;

    /// <summary>Maximum arguments per profile.</summary>
    private const int MaximumArguments = 32;

    /// <summary>Maximum encoded registry length.</summary>
    private const int MaximumBytes = 1024 * 1024;

    /// <summary>Serializes local readers and writers.</summary>
    private static readonly Lock _sync = new();

    /// <summary>Requires well-formed Unicode.</summary>
    private static readonly UTF8Encoding _utf8 = new(false, true);

    /// <summary>Characters interpreted by common command shells.</summary>
    private static readonly System.Buffers.SearchValues<char> _operators = System.Buffers.SearchValues.Create(";&|<>`\"'$()");

    /// <summary>The registry path.</summary>
    private readonly string _path;

    /// <summary>Initializes a new instance of the <see cref="CliProfileStore"/> class.</summary>
    /// <param name="folder">Private Master state directory.</param>
    internal CliProfileStore(string folder)
    {
        var root = StoragePath.FullName(folder);
        CheckPath(root);
        PrivateFile.CreateFolder(root);
        _path = Path.Combine(root, "cli-profiles.json");
        CheckPath(_path);
    }

    /// <summary>Loads the validated profiles, or an empty list for a new profile.</summary>
    /// <returns>The reviewed terminal definitions.</returns>
    internal CliProfile[] Load()
    {
        lock (_sync)
        {
            return Read();
        }
    }

    /// <summary>Replaces profiles only after validating both old and new data.</summary>
    /// <param name="profiles">The complete reviewed replacement.</param>
    /// <exception cref="ArgumentException">A definition exceeds its limits.</exception>
    internal void Save(CliProfile[] profiles)
    {
        Validate(profiles);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(profiles, CliProfileJson.Default.CliProfileArray);
        if (bytes.Length > MaximumBytes)
        {
            throw new ArgumentException("CLI profiles exceed the storage limit.", nameof(profiles));
        }

        lock (_sync)
        {
            _ = Read();
            CheckPath(_path);
            PrivateFile.Write(_path, bytes);
        }
    }

    /// <summary>Rejects invalid profiles before applying any replacement.</summary>
    /// <param name="profiles">Candidate definitions.</param>
    /// <exception cref="ArgumentException">A definition is invalid.</exception>
    private static void Validate(CliProfile[] profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        if (profiles.Length > MaximumProfiles)
        {
            throw new ArgumentException("Save up to 32 CLI profiles.", nameof(profiles));
        }

        HashSet<string> names = [with(StringComparer.OrdinalIgnoreCase)];
        foreach (var profile in profiles)
        {
            ArgumentNullException.ThrowIfNull(profile);
            Text(profile.Name, MaximumName, false);
            Text(profile.Executable, MaximumText, false);
            if (!names.Add(profile.Name.Trim()) || profile.Arguments is null || profile.Arguments.Length > MaximumArguments)
            {
                throw new ArgumentException("Choose distinct profile names and at most 32 arguments.", nameof(profiles));
            }

            Executable(profile.Executable);
            foreach (var argument in profile.Arguments)
            {
                Text(argument, MaximumText, true);
            }
        }
    }

    /// <summary>Requires a literal command or absolute executable path.</summary>
    /// <param name="value">Executable token.</param>
    /// <exception cref="ArgumentException">The token contains inline shell syntax.</exception>
    private static void Executable(string value)
    {
        if (value.AsSpan().IndexOfAny(_operators) >= 0 || value[0] == '-' || value != value.Trim())
        {
            throw new ArgumentException("Choose one executable name or absolute path without shell expressions.", nameof(value));
        }

        if (Path.IsPathFullyQualified(value))
        {
            return;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-' or '.'))
            {
                throw new ArgumentException("Use a command name or an absolute executable path.", nameof(value));
            }
        }
    }

    /// <summary>Checks bounded single-line, well-formed text.</summary>
    /// <param name="value">Field value.</param>
    /// <param name="maximum">Length and UTF-8 byte bound.</param>
    /// <param name="empty">Whether empty text is allowed.</param>
    /// <exception cref="ArgumentException">The field is outside the bounds.</exception>
    private static void Text(string value, int maximum, bool empty)
    {
        ArgumentNullException.ThrowIfNull(value);
        if ((!empty && string.IsNullOrWhiteSpace(value)) || value.Length > maximum || _utf8.GetByteCount(value) > maximum)
        {
            throw new ArgumentException("CLI profile text is empty or too long.", nameof(value));
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                throw new ArgumentException("CLI profile fields cannot contain control characters.", nameof(value));
            }
        }
    }

    /// <summary>Rejects user-controlled aliases for storage files and directories.</summary>
    /// <param name="path">Registry path.</param>
    /// <exception cref="IOException">An existing component redirects access.</exception>
    private static void CheckPath(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            var exists = Path.Exists(current);
            if (new FileInfo(current).LinkTarget is not null || (exists && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0))
            {
                throw new IOException("CLI profiles must be stored without symbolic links.");
            }
        }
    }

    /// <summary>Rejects duplicate JSON fields, including profile fields nested in arrays.</summary>
    /// <param name="value">Current JSON value.</param>
    /// <exception cref="JsonException">A property is repeated.</exception>
    private static void UniqueFields(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            HashSet<string> names = [with(StringComparer.OrdinalIgnoreCase)];
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new JsonException("CLI profile fields must appear once.");
                }

                UniqueFields(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                UniqueFields(item);
            }
        }
    }

    /// <summary>Preserves corrupt or oversized data for explicit repair.</summary>
    /// <returns>Validated saved profiles.</returns>
    /// <exception cref="IOException">The existing registry cannot be used.</exception>
    private CliProfile[] Read()
    {
        CheckPath(_path);
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is <= 0 or > MaximumBytes)
            {
                throw new IOException("CLI profiles exceed their storage limit or are empty.");
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            using var document = JsonDocument.Parse(bytes);
            UniqueFields(document.RootElement);
            var profiles = JsonSerializer.Deserialize(bytes, CliProfileJson.Default.CliProfileArray) ?? throw new IOException("CLI profiles cannot be null.");
            Validate(profiles);
            return profiles;
        }
        catch (FileNotFoundException)
        {
            return [];
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            throw new IOException("Saved CLI profiles are invalid. Repair or restore the file before saving profiles.", error);
        }
    }
}
