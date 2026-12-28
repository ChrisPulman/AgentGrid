// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Orchestration;

/// <summary>Stores approved bot settings and execution history in the node profile.</summary>
/// <param name="folder">Private node profile directory.</param>
internal sealed partial class BotRegistry(string folder)
{
    /// <summary>The maximum number of service identities.</summary>
    internal const int MaximumBots = 100;

    /// <summary>The maximum retained execution records per bot.</summary>
    internal const int MaximumRuns = 200;

    /// <summary>The maximum encoded registry size.</summary>
    private const int MaximumBytes = 4 * 1024 * 1024;

    /// <summary>Reads only a complete validated registry.</summary>
    /// <returns>The registered service identities.</returns>
    /// <exception cref="InvalidDataException">The registry is corrupt or exceeds its bounds.</exception>
    internal BotRegistryEntry[] Load()
    {
        var path = Location();
        if (!File.Exists(path))
        {
            return [];
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > MaximumBytes)
        {
            throw new InvalidDataException("The bot registry exceeds its storage limit.");
        }

        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        try
        {
            var entries = JsonSerializer.Deserialize(bytes, BotRegistryJsonContext.Default.BotRegistryEntryArray)
                ?? throw new InvalidDataException("The bot registry is incomplete.");
            Validate(entries);
            return entries;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("The bot registry cannot be read safely.", error);
        }
    }

    /// <summary>Validates the complete replacement before atomically persisting it.</summary>
    /// <param name="entries">All approved bots and their histories.</param>
    /// <exception cref="ArgumentNullException">The entries are missing.</exception>
    /// <exception cref="InvalidDataException">An entry is invalid or storage bounds are exceeded.</exception>
    internal void Save(BotRegistryEntry[] entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Validate(entries);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(entries, BotRegistryJsonContext.Default.BotRegistryEntryArray);
        if (bytes.Length > MaximumBytes)
        {
            throw new InvalidDataException("The bot registry exceeds its storage limit.");
        }

        PrivateFile.Write(Location(), bytes);
    }

    /// <summary>Rejects redirected node storage and creates the private profile if required.</summary>
    /// <returns>The registry filename.</returns>
    /// <exception cref="IOException">A storage component redirects access.</exception>
    private string Location()
    {
        var root = Path.GetFullPath(folder);
        for (var current = new DirectoryInfo(root); current is not null; current = current.Parent)
        {
            if (current.LinkTarget is not null || (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0))
            {
                throw new IOException("The bot registry profile must not contain linked folders.");
            }
        }

        PrivateFile.CreateFolder(root);
        var path = Path.Combine(root, "bots.json");
        var file = new FileInfo(path);
        if (file.LinkTarget is not null || (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) != 0))
        {
            throw new IOException("The bot registry must not be a linked file.");
        }

        return path;
    }
}
