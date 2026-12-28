// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Plugins;

/// <summary>Preserves one approved snapshot and its rollback candidate per publisher-scoped identifier.</summary>
/// <param name="folder">The private profile directory for plugins.</param>
internal sealed class PluginStore(string folder)
{
    /// <summary>The stored active package.</summary>
    private const string Current = "current";

    /// <summary>The rollback candidate.</summary>
    private const string Previous = "previous";

    /// <summary>Upper bound for two escaped manifests and provenance metadata.</summary>
    private const int MaxBytes = 524_288;

    /// <summary>Gets the number of inaccessible packages skipped at startup.</summary>
    internal int Failures { get; private set; }

    /// <summary>Recognizes recoverable package and storage failures.</summary>
    /// <param name="error">The exception.</param>
    /// <returns>Whether the error can be reported to the owner.</returns>
    internal static bool IsFailure(Exception error) => error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException
        or ArgumentException or InvalidOperationException or NotSupportedException or FormatException or System.ComponentModel.Win32Exception or TimeoutException;

    /// <summary>Loads the approved records, isolating incompatible or corrupt installations.</summary>
    /// <returns>Active snapshots indexed by identifier.</returns>
    internal SortedDictionary<string, PluginPackage> Load()
    {
        var active = new SortedDictionary<string, PluginPackage>(StringComparer.Ordinal);
        Failures = 0;
        try
        {
            if (Directory.Exists(folder))
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
                {
                    LoadOne(active, file);
                }
            }
        }
        catch (Exception error) when (IsFailure(error))
        {
            Failures++;
        }

        return active;
    }

    /// <summary>Replaces the approved snapshot, retaining the previous version.</summary>
    /// <param name="next">The exact package from permission review.</param>
    /// <exception cref="InvalidDataException">The update conflicts with the installed publisher, source or revision.</exception>
    internal void Activate(PluginPackage next)
    {
        var path = FilePath(next.Manifest.Id);
        var old = File.Exists(path) ? Read(path, Current) : null;
        if (old is not null && (old.Manifest.Author != next.Manifest.Author || old.Origin != next.Origin || old.Manifest.Version == next.Manifest.Version))
        {
            throw new InvalidDataException("An update requires the same source and publisher and a different version. Revoke the installed plugin to change its source.");
        }

        var record = new JsonObject { [Current] = Encode(next), [Previous] = old is null ? null : Encode(old) };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(record, PluginJsonContext.Default.JsonObject);
        if (bytes.Length > MaxBytes)
        {
            throw new InvalidDataException("The plugin record is too large.");
        }

        PrivateFile.CreateFolder(folder);
        PrivateFile.Write(path, bytes);
    }

    /// <summary>Finds the last approved version for fresh review.</summary>
    /// <param name="id">An installed identifier.</param>
    /// <returns>The previous version, if any.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal PluginPackage? Rollback(string id) => Read(FilePath(id), Previous);

    /// <summary>Removes approval and all retained snapshots.</summary>
    /// <param name="id">An installed identifier.</param>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal void Revoke(string id) => File.Delete(FilePath(id));

    /// <summary>Stores a validated snapshot.</summary>
    /// <param name="package">The approved package.</param>
    /// <returns>Its JSON representation.</returns>
    private static JsonObject Encode(PluginPackage package) => new()
    {
        [nameof(package.Json)] = package.Json,
        [nameof(package.Origin)] = package.Origin,
        [nameof(package.Commit)] = package.Commit,
        [nameof(package.Digest)] = package.Digest,
    };

    /// <summary>Checks the package bytes before making contributions visible.</summary>
    /// <param name="path">The record file.</param>
    /// <param name="key">Which snapshot to inspect.</param>
    /// <returns>A verified package or an absent rollback slot.</returns>
    /// <exception cref="InvalidDataException">The record is damaged.</exception>
    private static PluginPackage? Read(string path, string key)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes)
        {
            throw new InvalidDataException();
        }

        var value = JsonNode.Parse(stream)?[key];
        if (value is null)
        {
            return key == Previous ? null : throw new InvalidDataException();
        }

        var result = new PluginPackage(Field(value, nameof(PluginPackage.Json)), Field(value, nameof(PluginPackage.Origin)), Field(value, nameof(PluginPackage.Commit)));
        var expected = Field(value, nameof(PluginPackage.Digest));
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(result.Digest), Encoding.UTF8.GetBytes(expected)) ? result : throw new InvalidDataException();
    }

    /// <summary>Reads a required record field.</summary>
    /// <param name="value">The record.</param>
    /// <param name="name">The field.</param>
    /// <returns>The stored text.</returns>
    /// <exception cref="InvalidDataException">A field is missing.</exception>
    private static string Field(JsonNode value, string name) => value[name]?.GetValue<string>() ?? throw new InvalidDataException();

    /// <summary>Loads one independent file.</summary>
    /// <param name="active">The approved snapshots.</param>
    /// <param name="file">The candidate path.</param>
    private void LoadOne(SortedDictionary<string, PluginPackage> active, string file)
    {
        try
        {
            var package = Read(file, Current)!;
            if (file == FilePath(package.Manifest.Id))
            {
                active.Add(package.Manifest.Id, package);
                return;
            }
        }
        catch (Exception error) when (IsFailure(error))
        {
            Failures++;
            return;
        }

        Failures++;
    }

    /// <summary>Uses an opaque name to avoid reserved platform paths.</summary>
    /// <param name="id">The publisher-scoped identifier.</param>
    /// <returns>The private record path.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private string FilePath(string id) =>
        Path.Combine(folder, $"{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))}.json");
}
