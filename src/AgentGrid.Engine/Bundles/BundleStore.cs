// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Bundles;

/// <summary>Keeps approved plugin snapshots separate from provider and project settings.</summary>
/// <param name="root">The node owner's bundle storage.</param>
internal sealed class BundleStore(string root)
{
    /// <summary>The immutable source document in a revision.</summary>
    private const string BundleFile = "bundle.json";

    /// <summary>The provider's plugin root in a revision.</summary>
    private const string PluginFolder = "plugin";

    /// <summary>Reads a portable bundle without installing or executing it.</summary>
    /// <param name="file">The bundle document.</param>
    /// <returns>The validated bundle and its approval digest.</returns>
    /// <exception cref="InvalidDataException">The bundle is malformed or too large.</exception>
    internal static (CapabilityBundle Bundle, string Digest) Review(string file)
    {
        const long maximumBytes = 4 * 1024 * 1024;
        if (new FileInfo(file).Length > maximumBytes)
        {
            throw new InvalidDataException("Bundle documents must be at most four megabytes.");
        }

        var bytes = File.ReadAllBytes(file);
        try
        {
            var bundle = JsonSerializer.Deserialize(bytes, BundleJsonContext.Default.CapabilityBundle)
                ?? throw new InvalidDataException("The bundle is empty.");
            Validate(bundle);
            return (bundle, Convert.ToHexString(SHA256.HashData(bytes)));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("The bundle document or plugin manifest is invalid.", exception);
        }
    }

    /// <summary>Installs or updates one explicitly approved revision.</summary>
    /// <param name="project">The exact project folder on this node.</param>
    /// <param name="file">The reviewed document.</param>
    /// <param name="approval">Its owner-approved digest.</param>
    /// <param name="update">Whether an existing bundle must be present.</param>
    /// <exception cref="InvalidOperationException">The operation does not match the installed state.</exception>
    internal void Install(string project, string file, string approval, bool update)
    {
        var (bundle, digest) = Review(file);
        Approve(digest, approval);
        using var lease = Acquire(project);
        var folder = Folder(project, bundle.Id);
        var state = ReadState(folder);
        if (update != (state is not null))
        {
            throw new InvalidOperationException(update ? "Install this bundle first." : "This bundle is already installed. Use update.");
        }

        if (state is not null)
        {
            Verify(folder, state.Current);
        }

        var snapshot = Path.Combine(folder, digest);
        if (Directory.Exists(snapshot))
        {
            Verify(folder, digest);
        }
        else
        {
            _ = Directory.CreateDirectory(folder);
            var staging = Path.Combine(folder, Guid.NewGuid().ToString("N"));
            _ = Directory.CreateDirectory(staging);
            try
            {
                File.Copy(file, Path.Combine(staging, BundleFile));

                // Re-read the copied bytes so a changed source cannot bypass digest approval.
                Approve(Review(Path.Combine(staging, BundleFile)).Digest, approval);
                foreach (var (name, content) in bundle.Files)
                {
                    var target = Path.Combine(staging, PluginFolder, name);
                    _ = Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllText(target, content);
                }

                Directory.Move(staging, snapshot);
            }
            finally
            {
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, recursive: true);
                }
            }
        }

        Save(folder, new(digest, state?.Current ?? string.Empty, true));
    }

    /// <summary>Disables a bundle or restores its previously approved revision.</summary>
    /// <param name="project">The project folder.</param>
    /// <param name="id">The bundle name.</param>
    /// <param name="approval">The current digest for disable, or previous digest for rollback.</param>
    /// <param name="rollback">Whether to restore the previous revision.</param>
    /// <exception cref="InvalidOperationException">The bundle is not installed.</exception>
    internal void Change(string project, string id, string approval, bool rollback)
    {
        using var lease = Acquire(project);
        var folder = Folder(project, id);
        var state = ReadState(folder) ?? throw new InvalidOperationException("The bundle is not installed.");
        var digest = rollback ? state.Previous : state.Current;
        Approve(digest, approval);
        if (rollback)
        {
            Verify(folder, state.Current);
            Verify(folder, digest);
        }

        Save(folder, rollback ? new(digest, state.Current, true) : state with { Enabled = false });
    }

    /// <summary>Lists installed bundles and both retained approval digests.</summary>
    /// <param name="project">The project folder.</param>
    /// <returns>The reviewed metadata and local state.</returns>
    /// <exception cref="InvalidDataException">A bundle install is incomplete.</exception>
    internal IEnumerable<(CapabilityBundle Bundle, BundleState State)> List(string project)
    {
        if (string.IsNullOrWhiteSpace(project))
        {
            yield break;
        }

        var folder = ProjectFolder(project);
        if (!Directory.Exists(folder))
        {
            yield break;
        }

        NoLinks(folder);
        foreach (var child in Directory.EnumerateDirectories(folder))
        {
            NoLinks(child);
            var state = ReadState(child) ?? throw new InvalidDataException("An incomplete bundle install needs owner recovery.");
            yield return (Review(Path.Combine(child, state.Current, BundleFile)).Bundle, state);
        }
    }

    /// <summary>Checks compatibility, permissions, integrity and local MCP availability before starting a provider.</summary>
    /// <param name="project">The exact owner-approved project folder.</param>
    /// <param name="kind">The chosen provider.</param>
    /// <param name="permission">The run permission.</param>
    /// <param name="cloud">Whether the provider runs remotely.</param>
    /// <returns>The local plugin directories to pass to Claude Code.</returns>
    /// <exception cref="InvalidOperationException">The selected provider or permission is incompatible.</exception>
    internal string[] Prepare(string project, AgentKind kind, PermissionLevel permission, bool cloud = false)
    {
        var plugins = new List<string>();
        foreach (var (bundle, state) in List(project))
        {
            if (!state.Enabled)
            {
                continue;
            }

            if (kind != AgentKind.Claude || cloud)
            {
                throw new InvalidOperationException($"Bundle {bundle.Id} requires local Claude Code with --plugin-dir support.");
            }

            if (permission < bundle.Permission)
            {
                throw new InvalidOperationException($"Bundle {bundle.Id} requires {bundle.Permission} permission.");
            }

            var folder = Folder(project, bundle.Id);
            Verify(folder, state.Current);
            CheckServers(bundle);
            plugins.Add(Path.Combine(folder, state.Current, PluginFolder));
        }

        return [.. plugins];
    }

    /// <summary>Requires approval of the exact reviewed bytes.</summary>
    /// <param name="digest">The revision digest.</param>
    /// <param name="approval">The owner's approval.</param>
    /// <exception cref="InvalidOperationException">Approval does not match the revision.</exception>
    private static void Approve(string digest, string approval)
    {
        if (!IsDigest(digest) || !IsDigest(approval) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(digest), Encoding.UTF8.GetBytes(approval)))
        {
            throw new InvalidOperationException("Review this exact bundle revision and supply its approval digest.");
        }
    }

    /// <summary>Rejects unsupported plugin components and nonportable paths.</summary>
    /// <param name="bundle">The portable bundle.</param>
    /// <exception cref="InvalidDataException">Required metadata is missing.</exception>
    private static void Validate(CapabilityBundle bundle)
    {
        CheckId(bundle.Id);
        if (string.IsNullOrWhiteSpace(bundle.Origin) || string.IsNullOrWhiteSpace(bundle.Version) || !Enum.IsDefined(bundle.Permission)
            || bundle.Files is null || bundle.Files.Count == 0)
        {
            throw new InvalidDataException("Origin, version, permissions and plugin files are required.");
        }

        ValidateFiles(bundle.Files);
        ValidateManifest(bundle);
    }

    /// <summary>Checks the portable file allowlist.</summary>
    /// <param name="files">The bundle files.</param>
    /// <exception cref="InvalidDataException">A file is unsupported.</exception>
    private static void ValidateFiles(Dictionary<string, string> files)
    {
        foreach (var (name, content) in files)
        {
            if (content is null || !SupportedPath(name))
            {
                throw new InvalidDataException("Only plugin metadata, skill documents and MCP configuration are supported.");
            }
        }
    }

    /// <summary>Checks provider metadata without accepting executable component references.</summary>
    /// <param name="bundle">The bundle.</param>
    /// <exception cref="InvalidDataException">Plugin metadata is unsupported or inconsistent.</exception>
    private static void ValidateManifest(CapabilityBundle bundle)
    {
        if (!bundle.Files.TryGetValue(".claude-plugin/plugin.json", out var metadata))
        {
            throw new InvalidDataException("A Claude Code plugin manifest is required.");
        }

        using var manifest = JsonDocument.Parse(metadata);
        foreach (var property in manifest.RootElement.EnumerateObject())
        {
            if (property.Name is not ("name" or "version" or "description"))
            {
                throw new InvalidDataException("Plugin manifests support name, version and description only.");
            }
        }

        if (manifest.RootElement.GetProperty("name").GetString() != bundle.Id || manifest.RootElement.GetProperty("version").GetString() != bundle.Version)
        {
            throw new InvalidDataException("Plugin name and version must match the bundle.");
        }
    }

    /// <summary>Checks local MCP executables without executing them.</summary>
    /// <param name="bundle">The approved bundle.</param>
    /// <exception cref="InvalidDataException">MCP configuration is missing its server map.</exception>
    private static void CheckServers(CapabilityBundle bundle)
    {
        if (!bundle.Files.TryGetValue(".mcp.json", out var text))
        {
            return;
        }

        using var document = JsonDocument.Parse(text);
        if (!document.RootElement.TryGetProperty("mcpServers", out var servers))
        {
            throw new InvalidDataException("MCP configuration requires a mcpServers object.");
        }

        foreach (var server in servers.EnumerateObject())
        {
            CheckServer(server);
        }
    }

    /// <summary>Rejects bundle names with filesystem semantics.</summary>
    /// <param name="id">The bundle or skill name.</param>
    /// <exception cref="InvalidDataException">The name has filesystem semantics.</exception>
    private static void CheckId(string id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64)
        {
            throw new InvalidDataException("Bundle names use ASCII letters, digits and hyphens only.");
        }

        foreach (var character in id)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '-')
            {
                throw new InvalidDataException("Bundle names use ASCII letters, digits and hyphens only.");
            }
        }
    }

    /// <summary>Normalizes macOS system aliases without following user-controlled storage links.</summary>
    /// <param name="path">An owner or project path.</param>
    /// <returns>The physical system prefix followed by the original path components.</returns>
    private static string SystemPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsMacOS())
        {
            var alias = full.StartsWith("/var/", StringComparison.Ordinal) ? "/var" : "/tmp";
            if (full.StartsWith($"{alias}/", StringComparison.Ordinal)
                && Directory.ResolveLinkTarget(alias, returnFinalTarget: true)?.FullName == $"/private{alias}")
            {
                return $"/private{full}";
            }
        }

        return full;
    }

    /// <summary>Rejects redirection through links anywhere in a storage path.</summary>
    /// <param name="path">The storage path.</param>
    /// <exception cref="InvalidDataException">Storage contains a link.</exception>
    private static void NoLinks(string path)
    {
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(current);
            }
            catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                continue;
            }

            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Bundle storage cannot contain symbolic links or junctions.");
            }
        }
    }

    /// <summary>Reads a local approval pointer.</summary>
    /// <param name="folder">The bundle folder.</param>
    /// <returns>The saved approval, or null before installation.</returns>
    /// <exception cref="InvalidDataException">Approval state is malformed.</exception>
    private static BundleState? ReadState(string folder)
    {
        var file = Path.Combine(folder, "state.json");
        NoLinks(file);
        BundleState? state;
        try
        {
            state = File.Exists(file) ? JsonSerializer.Deserialize(File.ReadAllBytes(file), BundleJsonContext.Default.BundleState) : null;
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Bundle approval state is invalid and needs owner recovery.", exception);
        }

        if (state is not null)
        {
            Approve(state.Current, state.Current);
            if (!string.IsNullOrEmpty(state.Previous))
            {
                Approve(state.Previous, state.Previous);
            }
        }

        return state;
    }

    /// <summary>Atomically replaces the approval pointer after staging succeeds.</summary>
    /// <param name="folder">The bundle folder.</param>
    /// <param name="state">The next approval pointer.</param>
    private static void Save(string folder, BundleState state)
    {
        var file = Path.Combine(folder, "state.json");
        NoLinks(file);
        PrivateFile.Write(file, JsonSerializer.SerializeToUtf8Bytes(state, BundleJsonContext.Default.BundleState));
    }

    /// <summary>Refuses changed or additional files before use.</summary>
    /// <param name="folder">The bundle folder.</param>
    /// <param name="digest">The approved revision.</param>
    /// <exception cref="InvalidDataException">Files changed after approval.</exception>
    private static void Verify(string folder, string digest)
    {
        Approve(digest, digest);
        var snapshot = Path.Combine(folder, digest);
        NoLinks(snapshot);
        NoLinks(Path.Combine(snapshot, BundleFile));
        var (bundle, actual) = Review(Path.Combine(snapshot, BundleFile));
        Approve(actual, digest);
        var plugin = Path.Combine(snapshot, PluginFolder);
        NoLinks(plugin);
        var files = CountFiles(plugin);
        if (files != bundle.Files.Count)
        {
            throw new InvalidDataException("Bundle files changed. Disable the bundle and recover it before dispatch.");
        }

        foreach (var (name, content) in bundle.Files)
        {
            var file = Path.Combine(plugin, name);
            NoLinks(file);
            if (!File.Exists(file) || File.ReadAllText(file) != content)
            {
                throw new InvalidDataException("Bundle files changed. Disable the bundle and recover it before dispatch.");
            }
        }
    }

    /// <summary>Counts snapshot files while rejecting links before descending into directories.</summary>
    /// <param name="folder">The plugin folder.</param>
    /// <returns>The file count.</returns>
    private static int CountFiles(string folder)
    {
        var count = 0;
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
        {
            NoLinks(entry);
            count += Directory.Exists(entry) ? CountFiles(entry) : 1;
        }

        return count;
    }

    /// <summary>Recognizes an encoded revision digest.</summary>
    /// <param name="value">The encoded digest.</param>
    /// <returns>Whether the encoding is valid.</returns>
    private static bool IsDigest(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 64)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Recognizes the supported provider file layout.</summary>
    /// <param name="name">The portable path.</param>
    /// <returns>Whether the path belongs to the supported subset.</returns>
    private static bool SupportedPath(string name)
    {
        switch (name.Split('/'))
        {
            case [".mcp.json"] or [".claude-plugin", "plugin.json"]:
                return true;
            case ["skills", var id, "SKILL.md"]:
            {
                CheckId(id);
                return true;
            }

            default:
                return false;
        }
    }

    /// <summary>Checks one local stdio MCP server declaration.</summary>
    /// <param name="server">The provider's server declaration.</param>
    /// <exception cref="InvalidOperationException">The executable or transport is unavailable.</exception>
    private static void CheckServer(JsonProperty server)
    {
        CheckServerFields(server.Value);
        if (!server.Value.TryGetProperty("command", out var command) || command.GetString() is not { } path || !IsExecutable(path)
            || (server.Value.TryGetProperty("type", out var type) && type.GetString() != "stdio"))
        {
            throw new InvalidOperationException($"MCP server {server.Name} needs an available absolute local executable path.");
        }
    }

    /// <summary>Rejects remote transports and unsupported provider extensions.</summary>
    /// <param name="server">The server configuration.</param>
    /// <exception cref="InvalidOperationException">The server uses an unsupported field.</exception>
    private static void CheckServerFields(JsonElement server)
    {
        foreach (var property in server.EnumerateObject())
        {
            if (property.Name is not ("command" or "args" or "env" or "type"))
            {
                throw new InvalidOperationException("Only local stdio MCP command, args, env and type settings are supported.");
            }
        }
    }

    /// <summary>Checks executable presence without launching it.</summary>
    /// <param name="path">The configured executable.</param>
    /// <returns>Whether the executable is locally available.</returns>
    private static bool IsExecutable(string path) => Path.IsPathFullyQualified(path) && File.Exists(path)
        && (OperatingSystem.IsWindows() || (File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0);

    /// <summary>Finds an exact local project binding outside the project tree.</summary>
    /// <param name="project">The project path.</param>
    /// <returns>The local owner storage folder.</returns>
    private string ProjectFolder(string project)
    {
        var path = Path.TrimEndingDirectorySeparator(SystemPath(project));
        if (OperatingSystem.IsWindows())
        {
            path = path.ToUpperInvariant();
        }

        var folder = Path.Combine(SystemPath(root), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path))));
        NoLinks(folder);
        return folder;
    }

    /// <summary>Finds one project bundle in local owner storage.</summary>
    /// <param name="project">The project folder.</param>
    /// <param name="id">The bundle name.</param>
    /// <returns>The bundle state folder.</returns>
    private string Folder(string project, string id)
    {
        CheckId(id);
        var folder = Path.Combine(ProjectFolder(project), id);
        NoLinks(folder);
        return folder;
    }

    /// <summary>Serializes owner changes across processes without locking project files.</summary>
    /// <param name="project">The local project binding.</param>
    /// <returns>The exclusive storage lease.</returns>
    /// <exception cref="InvalidOperationException">The project does not exist on this node.</exception>
    private FileStream Acquire(string project)
    {
        if (!Directory.Exists(project))
        {
            throw new InvalidOperationException("Choose an existing project folder on this node.");
        }

        var folder = ProjectFolder(project);
        _ = Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, ".lock");
        NoLinks(file);
        return new(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
}
