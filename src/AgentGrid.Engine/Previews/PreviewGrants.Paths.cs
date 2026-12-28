// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Settings;

namespace AgentGrid.Engine.Previews;

/// <summary>Validates workspace paths and live paired identities for service grants.</summary>
internal static partial class PreviewGrants
{
    /// <summary>Uppercase hexadecimal credential hash length.</summary>
    private const int HashLength = 64;

    /// <summary>Resolves one unique paired identity without accepting an ambiguous name.</summary>
    /// <param name="node">The validated node folder.</param>
    /// <param name="name">The selected master, or empty for the local master.</param>
    /// <returns>The credential hash.</returns>
    /// <exception cref="ArgumentException">The selected master is missing or ambiguous.</exception>
    internal static string MasterHash(string node, string name)
    {
        node = Folder(node, nameof(node));
        ArgumentNullException.ThrowIfNull(name);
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
    internal static bool IsPaired(string node, string hash)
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

    /// <summary>Rejects linked storage files.</summary>
    /// <param name="path">The file to check.</param>
    /// <exception cref="ArgumentException">The file is linked or is a directory.</exception>
    internal static void CheckFile(string path)
    {
        var file = new FileInfo(path);
        if (file.LinkTarget is not null || (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) != 0) || Directory.Exists(path))
        {
            throw new ArgumentException("A preview consent file is linked or is a directory.", nameof(path));
        }
    }

    /// <summary>Rejects missing, relative, traversing and linked directories before canonicalizing them.</summary>
    /// <param name="path">The requested directory.</param>
    /// <param name="parameter">The caller's parameter name.</param>
    /// <returns>The canonical, platform-comparable path.</returns>
    /// <exception cref="ArgumentException">The directory cannot be verified.</exception>
    internal static string Folder(string path, string parameter)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException("An existing absolute folder is required.", parameter);
        }

        CheckSegments(path, parameter);
        var full = Path.TrimEndingDirectorySeparator(StoragePath.FullName(path));
        if (OperatingSystem.IsWindows() && full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            throw new ArgumentException("Preview services require a local drive path.", parameter);
        }

        for (var current = new DirectoryInfo(full); current is not null; current = current.Parent)
        {
            if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new ArgumentException("A preview folder or its ancestor is missing or linked.", parameter);
            }
        }

        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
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

    /// <summary>Rejects ambiguous segments before path normalization.</summary>
    /// <param name="path">Workspace path.</param>
    /// <param name="parameter">Caller parameter name.</param>
    /// <exception cref="ArgumentException">The path has traversal segments.</exception>
    private static void CheckSegments(string path, string parameter)
    {
        foreach (var segment in path.AsSpan().SplitAny("/\\"))
        {
            var part = path.AsSpan()[segment];
            if (part.SequenceEqual(".".AsSpan()) || part.SequenceEqual("..".AsSpan()))
            {
                throw new ArgumentException("A preview folder cannot contain traversal segments.", parameter);
            }
        }
    }
}
