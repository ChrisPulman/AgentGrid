// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services;

/// <summary>Persists bounded project groups in the private Master directory.</summary>
internal sealed class ProjectGroupStore
{
    /// <summary>The maximum registry size.</summary>
    private const int MaximumBytes = 1024 * 1024;

    /// <summary>The maximum number of saved groups.</summary>
    private const int MaximumGroups = 512;

    /// <summary>The minimum number of project members.</summary>
    private const int MinimumProjects = 2;

    /// <summary>The maximum number of project members.</summary>
    private const int MaximumProjects = 32;

    /// <summary>The character and byte limit for names and branches.</summary>
    private const int MaximumText = 256;

    /// <summary>Serializes updates across local instances.</summary>
    private static readonly Lock _sync = new();

    /// <summary>Rejects malformed UTF-16 text.</summary>
    private static readonly UTF8Encoding _utf8 = new(false, true);

    /// <summary>The private Master directory.</summary>
    private readonly string _folder;

    /// <summary>The registry path.</summary>
    private readonly string _path;

    /// <summary>Initializes a new instance of the <see cref="ProjectGroupStore"/> class.</summary>
    /// <param name="folder">The private Master state directory.</param>
    internal ProjectGroupStore(string folder)
    {
        _folder = WorktreeValidation.PathKey(folder);
        CheckAncestors(_folder);
        PrivateFile.CreateFolder(_folder);
        _path = Path.Combine(_folder, "project-groups.json");
        CheckStorage();
    }

    /// <summary>Loads all groups, or an empty array for a new registry.</summary>
    /// <returns>The validated groups.</returns>
    internal ProjectGroup[] Load()
    {
        lock (_sync)
        {
            return Read().Groups;
        }
    }

    /// <summary>Inserts or updates a group by its stable identity.</summary>
    /// <param name="group">The group to save.</param>
    internal void Save(ProjectGroup group)
    {
        ValidateGroup(group);
        lock (_sync)
        {
            var groups = new List<ProjectGroup>(Read().Groups);
            var index = groups.FindIndex(item => item.Id == group.Id);
            if (index < 0)
            {
                groups.Add(group);
            }
            else
            {
                groups[index] = group;
            }

            Write(new() { Groups = [.. groups] });
        }
    }

    /// <summary>Removes a group by identity; an unknown identity has no effect.</summary>
    /// <param name="id">The group identity.</param>
    internal void Remove(Guid id)
    {
        lock (_sync)
        {
            var groups = new List<ProjectGroup>(Read().Groups);
            if (groups.RemoveAll(item => item.Id == id) != 0)
            {
                Write(new() { Groups = [.. groups] });
            }
        }
    }

    /// <summary>Validates one group and its members.</summary>
    /// <param name="group">The candidate group.</param>
    /// <exception cref="ArgumentException">The group or membership is invalid.</exception>
    private static void ValidateGroup(ProjectGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (group.Id == Guid.Empty || group.Projects is null || group.Projects.Length is < MinimumProjects or > MaximumProjects)
        {
            throw new ArgumentException("A group requires an identity and two to 32 distinct projects.", nameof(group));
        }

        var ids = new HashSet<Guid>();
        foreach (var id in group.Projects)
        {
            if (id == Guid.Empty || !ids.Add(id))
            {
                throw new ArgumentException("Project identities must be nonempty and distinct.", nameof(group));
            }
        }

        RequireText(group.Name, MaximumText, false);
        RequireText(group.Branch, MaximumText, true);
        RequireBranch(group);
    }

    /// <summary>Rejects option-like or multi-token branch names.</summary>
    /// <param name="group">The group containing the branch.</param>
    /// <exception cref="ArgumentException">The branch is unsafe.</exception>
    private static void RequireBranch(ProjectGroup group)
    {
        if (group.Branch.StartsWith('-'))
        {
            throw new ArgumentException("The optional branch must be a safe reference token.", nameof(group));
        }

        foreach (var character in group.Branch)
        {
            if (char.IsWhiteSpace(character))
            {
                throw new ArgumentException("The optional branch must be a safe reference token.", nameof(group));
            }
        }
    }

    /// <summary>Checks bounded, well-formed plain text.</summary>
    /// <param name="value">The text to validate.</param>
    /// <param name="maximum">The character and byte limit.</param>
    /// <param name="allowEmpty">Whether an empty value is accepted.</param>
    /// <exception cref="ArgumentException">The text is outside the allowed bounds.</exception>
    private static void RequireText(string value, int maximum, bool allowEmpty)
    {
        ArgumentNullException.ThrowIfNull(value);
        if ((!allowEmpty && string.IsNullOrWhiteSpace(value)) || value.Length > maximum || _utf8.GetByteCount(value) > maximum)
        {
            throw new ArgumentException("Group text is empty, invalid or exceeds its storage limit.", nameof(value));
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                throw new ArgumentException("Group text contains unsupported control characters.", nameof(value));
            }
        }
    }

    /// <summary>Checks the version, registry bounds and unique group identities.</summary>
    /// <param name="data">The candidate registry.</param>
    /// <exception cref="ArgumentException">The schema or group list is invalid.</exception>
    private static void Validate(ProjectGroupData data)
    {
        if (data.Version != 1 || data.Groups is null || data.Groups.Length > MaximumGroups)
        {
            throw new ArgumentException("The project group registry version or count is unsupported.", nameof(data));
        }

        var ids = new HashSet<Guid>();
        foreach (var group in data.Groups)
        {
            ValidateGroup(group);
            if (!ids.Add(group.Id))
            {
                throw new ArgumentException("The registry contains duplicate group identities.", nameof(data));
            }
        }
    }

    /// <summary>Rejects symbolic links in existing path components.</summary>
    /// <param name="path">The path to inspect.</param>
    /// <exception cref="IOException">A path component is linked.</exception>
    private static void CheckAncestors(string path)
    {
        for (var current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            var info = new FileInfo(current);
            var exists = File.Exists(current) || Directory.Exists(current);
            if (info.LinkTarget is not null || (exists && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0))
            {
                throw new IOException("Project group settings must be reached without symbolic links.");
            }
        }
    }

    /// <summary>Rejects duplicate properties throughout the registry JSON.</summary>
    /// <param name="element">The current JSON value.</param>
    /// <exception cref="JsonException">A property appears twice.</exception>
    private static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new JsonException("Duplicate properties are not permitted.");
                }

                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                RejectDuplicateProperties(item);
            }
        }
    }

    /// <summary>Reads the registry without replacing invalid data.</summary>
    /// <returns>The validated registry.</returns>
    /// <exception cref="IOException">The saved registry is invalid.</exception>
    private ProjectGroupData Read()
    {
        CheckStorage();
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is <= 0 or > MaximumBytes)
            {
                throw new IOException("The project group registry is empty or exceeds its storage limit.");
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            using var document = JsonDocument.Parse(bytes);
            RejectDuplicateProperties(document.RootElement);
            var data = JsonSerializer.Deserialize(bytes, ProjectGroupJson.Default.ProjectGroupData) ?? throw new IOException("The project group registry cannot contain null.");
            Validate(data);
            return data;
        }
        catch (FileNotFoundException)
        {
            return new();
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException)
        {
            throw new IOException("The project group registry is invalid. Repair or restore its existing file before changing groups.", exception);
        }
    }

    /// <summary>Writes the validated registry atomically and privately.</summary>
    /// <param name="data">The replacement registry.</param>
    /// <exception cref="ArgumentException">The registry exceeds its storage limit.</exception>
    private void Write(ProjectGroupData data)
    {
        Validate(data);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, ProjectGroupJson.Default.ProjectGroupData);
        if (bytes.Length > MaximumBytes)
        {
            throw new ArgumentException("The project group registry exceeds its storage limit.", nameof(data));
        }

        CheckStorage();
        PrivateFile.Write(_path, bytes);
    }

    /// <summary>Checks that the private folder and registry paths are suitable.</summary>
    /// <exception cref="IOException">The private directory or registry is unavailable.</exception>
    private void CheckStorage()
    {
        CheckAncestors(_folder);
        CheckAncestors(_path);
        if (!Directory.Exists(_folder) || Directory.Exists(_path))
        {
            throw new IOException("The private project group directory or registry file is unavailable.");
        }
    }
}
