// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Terminals;

/// <summary>Stores the node owner's terminal grants for exact projects and paired masters.</summary>
public static class TerminalConsent
{
    /// <summary>The name of the private grant directory.</summary>
    private const string GrantFolder = "terminal-consents";

    /// <summary>The number of hexadecimal characters in a credential hash.</summary>
    private const int HashLength = 64;

    /// <summary>Grants or revokes access for one locally selected master and project.</summary>
    /// <param name="nodeFolder">The node owner's existing state directory.</param>
    /// <param name="projectFolder">The exact existing project directory.</param>
    /// <param name="masterName">The unique paired master name, or empty for the local master.</param>
    /// <param name="allowed">Whether access is granted.</param>
    /// <exception cref="ArgumentException">A directory or master cannot be identified safely.</exception>
    public static void Set(string nodeFolder, string projectFolder, string masterName, bool allowed)
    {
        var node = Folder(nodeFolder, nameof(nodeFolder));
        var project = Folder(projectFolder, nameof(projectFolder));
        ArgumentNullException.ThrowIfNull(masterName);
        var hash = FindMaster(node, masterName);
        var directory = Path.Combine(node, GrantFolder);
        if (!Directory.Exists(directory))
        {
            PrivateFile.CreateFolder(directory);
        }

        _ = Folder(directory, nameof(nodeFolder));
        var path = GrantPath(directory, project, hash);
        CheckFile(path);
        if (allowed)
        {
            PrivateFile.Write(path, "1\n"u8);
        }
        else
        {
            File.Delete(path);
        }
    }

    /// <summary>Checks a live credential and its exact project grant without changing the store.</summary>
    /// <param name="nodeFolder">The node state directory.</param>
    /// <param name="projectFolder">The exact project directory.</param>
    /// <param name="hash">The authenticated peer's credential hash.</param>
    /// <returns>Whether the local owner has granted access and the master remains paired.</returns>
    internal static bool Allows(string nodeFolder, string projectFolder, string hash)
    {
        try
        {
            var node = Folder(nodeFolder, nameof(nodeFolder));
            var project = Folder(projectFolder, nameof(projectFolder));
            if (!IsPaired(node, hash))
            {
                return false;
            }

            var directory = Folder(Path.Combine(node, GrantFolder), nameof(nodeFolder));
            var path = GrantPath(directory, project, hash);
            CheckFile(path);
            return File.Exists(path) && PrivateFile.Read(path).AsSpan().SequenceEqual("1\n"u8);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Resolves one unique paired identity without accepting an ambiguous name.</summary>
    /// <param name="node">The validated node folder.</param>
    /// <param name="name">The selected master, or empty for the local master.</param>
    /// <returns>The credential hash.</returns>
    /// <exception cref="ArgumentException">The selected master is missing or ambiguous.</exception>
    private static string FindMaster(string node, string name)
    {
        var store = new NodeStore(node);
        if (name.Length == 0)
        {
            var path = Path.Combine(node, "local.token");
            CheckFile(path);
            var token = store.LoadLocalToken();
            return token.Length > 0 ? Secrets.Hash(token) : throw new ArgumentException("The local master token is invalid.", nameof(name));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        CheckFile(Path.Combine(node, "masters.json"));
        var matches = Array.FindAll(store.LoadMasters(), master => master is not null && string.Equals(master.Name, name, StringComparison.OrdinalIgnoreCase));
        return matches is [{ TokenHash: { Length: > 0 } hash }] && ValidHash(hash)
            ? hash
            : throw new ArgumentException("The paired master name is missing or ambiguous.", nameof(name));
    }

    /// <summary>Checks the current local token and paired-master list, so removed masters lose access.</summary>
    /// <param name="node">The validated node folder.</param>
    /// <param name="hash">The authenticated credential hash.</param>
    /// <returns>Whether the hash still belongs to a master.</returns>
    private static bool IsPaired(string node, string hash)
    {
        if (!ValidHash(hash))
        {
            return false;
        }

        var local = Path.Combine(node, "local.token");
        CheckFile(local);
        if (File.Exists(local))
        {
            var token = Encoding.UTF8.GetString(PrivateFile.Read(local));
            if (token.Length > 0 && Secrets.AreEqual(Secrets.Hash(token), hash))
            {
                return true;
            }
        }

        CheckFile(Path.Combine(node, "masters.json"));
        return Array.Exists(new NodeStore(node).LoadMasters(), master => master is not null && master.TokenHash is { Length: > 0 } tokenHash && Secrets.AreEqual(tokenHash, hash));
    }

    /// <summary>Checks that a hash has the format used by node pairing.</summary>
    /// <param name="hash">The candidate.</param>
    /// <returns>Whether it is an uppercase SHA-256 hex string.</returns>
    private static bool ValidHash(string? hash)
    {
        if (hash is not { Length: HashLength })
        {
            return false;
        }

        foreach (var character in hash)
        {
            if (character is not (>= '0' and <= '9' or >= 'A' and <= 'F'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Derives an opaque file name without putting credential hashes or paths into names.</summary>
    /// <param name="directory">The private grant directory.</param>
    /// <param name="project">The canonical project.</param>
    /// <param name="hash">The credential hash.</param>
    /// <returns>The grant file path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GrantPath(string directory, string project, string hash) => Path.Combine(directory, Secrets.Hash($"{project}\0{hash}"));

    /// <summary>Rejects linked storage files.</summary>
    /// <param name="path">The file to check.</param>
    /// <exception cref="ArgumentException">The file is linked or is a directory.</exception>
    private static void CheckFile(string path)
    {
        var file = new FileInfo(path);
        if (file.LinkTarget is not null || (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) != 0) || Directory.Exists(path))
        {
            throw new ArgumentException("A terminal consent file is linked or is a directory.", nameof(path));
        }
    }

    /// <summary>Rejects missing, relative, traversing and linked directories before canonicalizing them.</summary>
    /// <param name="path">The requested directory.</param>
    /// <param name="parameter">The caller's parameter name.</param>
    /// <returns>The canonical, platform-comparable path.</returns>
    /// <exception cref="ArgumentException">The directory cannot be verified.</exception>
    private static string Folder(string path, string parameter)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException("An existing absolute folder is required.", parameter);
        }

        foreach (var segment in path.AsSpan().SplitAny("/\\"))
        {
            var part = path.AsSpan()[segment];
            if (part.SequenceEqual(".".AsSpan()) || part.SequenceEqual("..".AsSpan()))
            {
                throw new ArgumentException("A terminal folder cannot contain traversal segments.", parameter);
            }
        }

        var full = Path.TrimEndingDirectorySeparator(StoragePath.FullName(path));
        for (var current = new DirectoryInfo(full); current is not null; current = current.Parent)
        {
            if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new ArgumentException("A terminal folder or its ancestor is missing or linked.", parameter);
            }
        }

        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
    }
}
