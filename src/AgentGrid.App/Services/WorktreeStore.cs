// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services;

/// <summary>Keeps worktree settings and retained checkout identities in one bounded private atomic file.</summary>
internal sealed class WorktreeStore
{
    /// <summary>The private registry filename.</summary>
    private const string FileName = "worktrees.json";

    /// <summary>The maximum registry size in bytes.</summary>
    private const int MaximumBytes = 1024 * 1024;

    /// <summary>The maximum number of registered checkouts or project overrides.</summary>
    private const int MaximumEntries = 512;

    /// <summary>Serializes read-modify-write operations across local store instances.</summary>
    private static readonly Lock _sync = new();

    /// <summary>The private Master state directory.</summary>
    private readonly string _folder;

    /// <summary>The private atomic registry path.</summary>
    private readonly string _path;

    /// <summary>Initializes a new instance of the <see cref="WorktreeStore"/> class.</summary>
    /// <param name="folder">The private Master state directory.</param>
    internal WorktreeStore(string folder)
    {
        _folder = WorktreeValidation.PathKey(folder);
        CheckAncestors(_folder);
        PrivateFile.CreateFolder(_folder);
        _path = Path.Combine(_folder, FileName);
        CheckStorage();
    }

    /// <summary>Reads validated global defaults, or built-in settings on a genuinely new store.</summary>
    /// <returns>The saved defaults.</returns>
    internal WorktreeOptions DefaultOptions()
    {
        lock (_sync)
        {
            return Load().Defaults;
        }
    }

    /// <summary>Reads an exact local project's explicit override without inheriting unrelated projects.</summary>
    /// <param name="root">The source root, or empty to read global defaults.</param>
    /// <returns>The explicit override, or null when the project inherits defaults.</returns>
    internal WorktreeOptions? ProjectOptions(string root)
    {
        var key = root.Length == 0 ? string.Empty : WorktreeValidation.PathKey(root);
        lock (_sync)
        {
            var data = Load();
            return key.Length == 0 ? data.Defaults : Array.Find(data.Projects, item => WorktreeValidation.Paths.Equals(item.Root, key))?.Options;
        }
    }

    /// <summary>Updates global defaults or one exact project override; null removes an override.</summary>
    /// <param name="root">The source root, or empty for global defaults.</param>
    /// <param name="options">The explicit settings, or null to inherit or reset defaults.</param>
    internal void SaveOptions(string root, WorktreeOptions? options)
    {
        var key = root.Length == 0 ? string.Empty : WorktreeValidation.PathKey(root);
        if (options is not null)
        {
            WorktreeValidation.Options(options);
        }

        lock (_sync)
        {
            var data = Load();
            if (key.Length == 0)
            {
                Write(data with { Defaults = options ?? new() });
                return;
            }

            var projects = new List<WorktreeProjectOptions>(data.Projects);
            _ = projects.RemoveAll(item => WorktreeValidation.Paths.Equals(item.Root, key));
            if (options is not null)
            {
                projects.Add(new(key, options));
            }

            Write(data with { Projects = [.. projects] });
        }
    }

    /// <summary>Reads all retained lifecycle entries for exactly one local project.</summary>
    /// <param name="root">The source project's absolute local root.</param>
    /// <returns>The project's active, archived and removed records.</returns>
    internal WorktreeEntry[] Entries(string root)
    {
        var key = WorktreeValidation.PathKey(root);
        lock (_sync)
        {
            return Array.FindAll(Load().Entries, entry => WorktreeValidation.Paths.Equals(entry.Root, key));
        }
    }

    /// <summary>Upserts an existing stable identity without allowing it to move to another root or target.</summary>
    /// <param name="entry">The reviewed checkout record.</param>
    internal void Save(WorktreeEntry entry)
    {
        var candidate = WorktreeValidation.Entry(entry);
        lock (_sync)
        {
            var data = Load();
            var entries = new List<WorktreeEntry>(data.Entries);
            var index = entries.FindIndex(item => item.Id == candidate.Id);
            RequireIdentity(entries, candidate, index);
            if (index >= 0)
            {
                entries[index] = candidate;
            }
            else
            {
                entries.Add(candidate);
            }

            Write(data with { Entries = [.. entries] });
        }
    }

    /// <summary>Finds a retained checkout by exact target path across all local source projects.</summary>
    /// <param name="target">The absolute checkout path.</param>
    /// <returns>The matching active, archived or removed identity, or null.</returns>
    internal WorktreeEntry? Find(string target)
    {
        var key = WorktreeValidation.PathKey(target);
        lock (_sync)
        {
            return Array.Find(Load().Entries, entry => WorktreeValidation.Paths.Equals(entry.Target, key));
        }
    }

    /// <summary>Protects immutable identity bindings and target uniqueness during an upsert.</summary>
    /// <param name="entries">The current entries.</param>
    /// <param name="candidate">The normalized update.</param>
    /// <param name="index">The previous stable identity index, or minus one.</param>
    /// <exception cref="ArgumentException">An identity or target belongs to another checkout.</exception>
    private static void RequireIdentity(List<WorktreeEntry> entries, WorktreeEntry candidate, int index)
    {
        if (index >= 0 && (!WorktreeValidation.Paths.Equals(entries[index].Root, candidate.Root) || !WorktreeValidation.Paths.Equals(entries[index].Target, candidate.Target)))
        {
            throw new ArgumentException("An existing worktree identity cannot change its source or checkout path.", nameof(candidate));
        }

        if (entries.Exists(item => item.Id != candidate.Id && WorktreeValidation.Paths.Equals(item.Target, candidate.Target)))
        {
            throw new ArgumentException("The checkout target already has a different registered identity.", nameof(candidate));
        }
    }

    /// <summary>Checks existing storage ancestors without following symbolic links.</summary>
    /// <param name="path">The private directory or file path.</param>
    /// <exception cref="IOException">An existing component is linked.</exception>
    private static void CheckAncestors(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            var info = new FileInfo(current);
            var exists = File.Exists(current) || Directory.Exists(current);
            if (info.LinkTarget is not null || (exists && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0))
            {
                throw new IOException("Worktree settings must be reached without symbolic links.");
            }
        }
    }

    /// <summary>Validates all stored roots, settings, unique IDs and unique targets before any data is restored.</summary>
    /// <param name="data">The private registry contents.</param>
    /// <exception cref="ArgumentException">The version, bounds or a record is invalid.</exception>
    private static void Validate(WorktreeData data)
    {
        if (data.Version != 1 || data.Projects is null || data.Entries is null || data.Projects.Length > MaximumEntries || data.Entries.Length > MaximumEntries)
        {
            throw new ArgumentException("The worktree registry version or record count is unsupported.", nameof(data));
        }

        WorktreeValidation.Options(data.Defaults);
        var roots = new HashSet<string>(WorktreeValidation.Paths);
        foreach (var project in data.Projects)
        {
            if (!roots.Add(ValidateProject(project)))
            {
                throw new ArgumentException("The worktree registry contains a missing or duplicate project override.", nameof(data));
            }
        }

        ValidateEntries(data.Entries);
    }

    /// <summary>Checks that a stored project override retains its canonical local root.</summary>
    /// <param name="project">The persisted override.</param>
    /// <returns>The validated canonical root.</returns>
    /// <exception cref="ArgumentException">The override is missing or has an invalid path or options.</exception>
    private static string ValidateProject(WorktreeProjectOptions project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var root = WorktreeValidation.PathKey(project.Root);
        if (!string.Equals(root, project.Root, StringComparison.Ordinal))
        {
            throw new ArgumentException("A persisted project override must use its canonical local path.", nameof(project));
        }

        WorktreeValidation.Options(project.Options);
        return root;
    }

    /// <summary>Rejects missing checkout records and duplicate retained identities or targets.</summary>
    /// <param name="entries">The persisted checkout records.</param>
    /// <exception cref="ArgumentException">A checkout record, identity or target is invalid.</exception>
    private static void ValidateEntries(WorktreeEntry[] entries)
    {
        var ids = new HashSet<Guid>();
        var targets = new HashSet<string>(WorktreeValidation.Paths);
        foreach (var entry in entries)
        {
            var normalized = WorktreeValidation.Entry(entry);
            if (normalized != entry)
            {
                throw new ArgumentException("A persisted worktree must retain canonical source and checkout paths.", nameof(entries));
            }

            if (!ids.Add(normalized.Id) || !targets.Add(normalized.Target))
            {
                throw new ArgumentException("The worktree registry contains duplicate identities or checkout targets.", nameof(entries));
            }
        }
    }

    /// <summary>Reads a bounded state file and reports corrupt data without renaming, resetting or overwriting it.</summary>
    /// <returns>The valid state or a genuinely new registry.</returns>
    /// <exception cref="IOException">Existing registry data is invalid or cannot be safely read.</exception>
    private WorktreeData Load()
    {
        CheckStorage();
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is <= 0 or > MaximumBytes)
            {
                throw new IOException("The worktree registry is empty or exceeds its 1 MiB limit. Its existing contents have been retained.");
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            var data = JsonSerializer.Deserialize(bytes, WorktreeJson.Default.WorktreeData) ?? throw new IOException("The worktree registry cannot contain null.");
            Validate(data);
            return data;
        }
        catch (FileNotFoundException)
        {
            return new();
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            throw new IOException("The worktree registry is invalid. Repair or restore its existing file before changing worktree settings.", exception);
        }
    }

    /// <summary>Writes an entirely validated bounded registry through the private atomic file writer.</summary>
    /// <param name="data">The replacement contents.</param>
    /// <exception cref="ArgumentException">The registry is invalid or exceeds its storage limit.</exception>
    private void Write(WorktreeData data)
    {
        Validate(data);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, WorktreeJson.Default.WorktreeData);
        if (bytes.Length > MaximumBytes)
        {
            throw new ArgumentException("The worktree registry exceeds its 1 MiB storage limit.", nameof(data));
        }

        CheckStorage();
        PrivateFile.Write(_path, bytes);
    }

    /// <summary>Checks private storage without accepting a directory or symbolic link as a registry file.</summary>
    /// <exception cref="IOException">The private directory or file is missing, linked or unsuitable.</exception>
    private void CheckStorage()
    {
        CheckAncestors(_folder);
        CheckAncestors(_path);
        if (!Directory.Exists(_folder) || Directory.Exists(_path))
        {
            throw new IOException("The private worktree settings directory or registry file is unavailable.");
        }
    }
}
