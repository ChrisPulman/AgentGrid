// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.Node;

/// <summary>Atomically stores local target defaults and external credential paths.</summary>
internal sealed class TaskProfilesStore
{
    /// <summary>Bounded profile document size.</summary>
    private const int MaximumBytes = 1024 * 1024;

    /// <summary>Journal location.</summary>
    private readonly string _file;

    /// <summary>Initializes a new instance of the <see cref="TaskProfilesStore"/> class.</summary>
    /// <param name="folder">Optional isolated profile directory.</param>
    internal TaskProfilesStore(string? folder)
    {
        var root = folder ?? Environment.GetEnvironmentVariable("AGENTGRID_TASK_PROFILES");
        if (string.IsNullOrWhiteSpace(root))
        {
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgentGrid", "TaskCli");
        }

        _file = Path.Combine(StoragePath.FullName(root), "profiles.json");
        Check(_file);
    }

    /// <summary>Reads the latest committed document.</summary>
    /// <returns>The named targets.</returns>
    /// <exception cref="IOException">The file is malformed or oversized.</exception>
    internal TaskProfilesData Load()
    {
        Check(_file);
        try
        {
            using var file = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is 0 or > MaximumBytes)
            {
                throw new IOException("The CLI profile file is empty or exceeds one MiB.");
            }

            var data = JsonSerializer.Deserialize(file, TaskProfilesJson.Default.TaskProfilesData);
            if (data is null || data.Project is null || data.Environment is null || data.Projects is null || data.Environments is null
                || Array.Exists(data.Projects, static entry => entry is null || entry.Name is null || entry.Directory is null
                    || entry.Installation is null || entry.Model is null || entry.Environment is null)
                || Array.Exists(data.Environments, static entry => entry is null || entry.Name is null || entry.Config is null))
            {
                throw new IOException("The CLI profile file is invalid.");
            }

            return data;
        }
        catch (FileNotFoundException)
        {
            return new(string.Empty, string.Empty, [], []);
        }
        catch (DirectoryNotFoundException)
        {
            return new(string.Empty, string.Empty, [], []);
        }
        catch (JsonException error)
        {
            throw new IOException("The CLI profile file cannot be decoded.", error);
        }
    }

    /// <summary>Locks mutations across CLI processes.</summary>
    /// <returns>The held lock.</returns>
    internal FileStream Lease()
    {
        PrivateFile.CreateFolder(Path.GetDirectoryName(_file)!);
        var path = $"{_file}.lock";
        Check(path);
        return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    /// <summary>Replaces the complete journal in one operation.</summary>
    /// <param name="data">Updated target defaults.</param>
    /// <exception cref="IOException">The profile limit was reached.</exception>
    internal void Save(TaskProfilesData data)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, TaskProfilesJson.Default.TaskProfilesData);
        if (bytes.Length > MaximumBytes)
        {
            throw new IOException("The CLI profile file reached its one MiB limit.");
        }

        Check(_file);
        PrivateFile.Write(_file, bytes);
    }

    /// <summary>Finds the CLI-owned credential location.</summary>
    /// <param name="name">Validated environment name.</param>
    /// <returns>The private credential file path.</returns>
    /// <exception cref="IOException">The name or storage path is invalid.</exception>
    internal string CredentialPath(string name)
    {
        if (!TaskProfiles.ValidName(name))
        {
            throw new IOException("The managed environment name is invalid.");
        }

        var path = Path.Combine(Path.GetDirectoryName(_file)!, "credentials", $"{name}.json");
        Check(path);
        return path;
    }

    /// <summary>Removes only a credential created by this store.</summary>
    /// <param name="profile">The removed environment.</param>
    /// <exception cref="IOException">Managed storage was changed.</exception>
    internal void Forget(TaskEnvironmentProfile profile)
    {
        if (!profile.Managed)
        {
            return;
        }

        var expected = CredentialPath(profile.Name);
        if (!string.Equals(expected, profile.Config, StringComparison.Ordinal))
        {
            throw new IOException("The managed credential path is invalid.");
        }

        File.Delete(expected);
    }

    /// <summary>Rejects redirected storage components.</summary>
    /// <param name="path">Journal or lock path.</param>
    /// <exception cref="IOException">A path component redirects access.</exception>
    private static void Check(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (new FileInfo(current).LinkTarget is not null || (Path.Exists(current) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0))
            {
                throw new IOException("CLI profile storage cannot use linked files or directories.");
            }
        }
    }
}
