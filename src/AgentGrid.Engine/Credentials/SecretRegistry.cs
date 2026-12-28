// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Engine.Credentials;

/// <summary>Stores project and paired-owner scoped credential references.</summary>
/// <param name="node">Existing node profile.</param>
/// <param name="time">Optional clock for consent expiration checks.</param>
internal sealed partial class SecretRegistry(string node, TimeProvider? time = null)
{
    /// <summary>Private grant directory.</summary>
    private const string GrantFolder = "secret-consents";

    /// <summary>Maximum serialized inventory bytes.</summary>
    private const int MaximumBytes = 65_536;

    /// <summary>Maximum references per project.</summary>
    private const int MaximumGrants = 64;

    /// <summary>Serializes writers before the process-wide file lock.</summary>
    private static readonly Lock _gate = new();

    /// <summary>Returns references including expired grants for caller-side expiry checks.</summary>
    /// <param name="project">Exact project identifier.</param>
    /// <param name="owner">Authenticated paired credential hash.</param>
    /// <returns>References or an empty inventory when unavailable.</returns>
    internal SecretGrant[] List(Guid project, string owner)
    {
        try
        {
            var folder = PreviewGrants.Folder(node, nameof(node));
            if (project == Guid.Empty || !PreviewGrants.IsPaired(folder, owner))
            {
                return [];
            }

            var directory = PreviewGrants.Folder(Path.Combine(folder, GrantFolder), nameof(node));
            return Read(GrantPath(directory, project, owner));
        }
        catch (Exception error) when (error is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or FormatException)
        {
            return [];
        }
    }

    /// <summary>Registers an explicit, time-limited owner reference.</summary>
    /// <param name="project">Exact project.</param>
    /// <param name="masterName">Unique paired name or empty for the local owner.</param>
    /// <param name="grant">Approved provider reference.</param>
    /// <exception cref="ArgumentException">Consent has expired or exceeds one day.</exception>
    internal void Allow(Guid project, string masterName, SecretGrant grant)
    {
        Validate(grant);
        var now = (time ?? TimeProvider.System).GetUtcNow();
        if (grant.Expires <= now || grant.Expires > now.AddDays(1))
        {
            throw new ArgumentException("Credential consent must expire within one day.", nameof(grant));
        }

        Change(project, masterName, grant.Name, grant);
    }

    /// <summary>Revokes one approved reference.</summary>
    /// <param name="project">Exact project.</param>
    /// <param name="masterName">Unique paired name or local default.</param>
    /// <param name="name">Reserved environment name.</param>
    internal void Revoke(Guid project, string masterName, string name)
    {
        ValidateName(name);
        Change(project, masterName, name, null);
    }

    /// <summary>Derives an opaque project and owner storage path.</summary>
    /// <param name="directory">Private registry.</param>
    /// <param name="project">Exact project.</param>
    /// <param name="owner">Credential hash.</param>
    /// <returns>The grant filename.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GrantPath(string directory, Guid project, string owner) => Path.Combine(directory, Secrets.Hash($"{project:D}\0{owner}"));

    /// <summary>Writes versioned metadata, never credential values.</summary>
    /// <param name="grants">Validated grants.</param>
    /// <returns>UTF-8 inventory.</returns>
    /// <exception cref="IOException">Serialized metadata exceeds the storage limit.</exception>
    private static byte[] Serialize(IEnumerable<SecretGrant> grants)
    {
        var text = new StringBuilder("1\n");
        foreach (var grant in grants)
        {
            _ = text.Append(grant.Name).Append('\t').Append(grant.Source).Append('\t')
                .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(grant.Reference))).Append('\t')
                .Append(grant.Expires.ToString("O", CultureInfo.InvariantCulture)).Append('\n');
        }

        var bytes = Encoding.UTF8.GetBytes(text.ToString());
        return bytes.Length <= MaximumBytes ? bytes : throw new IOException("The project credential inventory is too large.");
    }

    /// <summary>Updates an inventory under an exclusive lock and atomic publication.</summary>
    /// <param name="project">Exact project.</param>
    /// <param name="masterName">Paired identity selection.</param>
    /// <param name="name">Reference environment key.</param>
    /// <param name="grant">Replacement or null for removal.</param>
    /// <exception cref="ArgumentException">The project or storage directory is invalid.</exception>
    /// <exception cref="IOException">The project inventory is full.</exception>
    private void Change(Guid project, string masterName, string name, SecretGrant? grant)
    {
        if (project == Guid.Empty)
        {
            throw new ArgumentException("A project identifier is required.", nameof(project));
        }

        var folder = PreviewGrants.Folder(node, nameof(node));
        var owner = PreviewGrants.MasterHash(folder, masterName);
        var directory = Path.Combine(folder, GrantFolder);
        if (new DirectoryInfo(directory).LinkTarget is not null)
        {
            throw new ArgumentException("Credential storage cannot be linked.", nameof(node));
        }

        PrivateFile.CreateFolder(directory);
        directory = PreviewGrants.Folder(directory, nameof(node));
        var path = GrantPath(directory, project, owner);
        var lockPath = $"{path}.lock";
        lock (_gate)
        {
            PreviewGrants.CheckFile(path);
            PreviewGrants.CheckFile(lockPath);
            _ = PrivateFile.TryCreate(lockPath, []);
            using var fileLock = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var grants = new SortedDictionary<string, SecretGrant>(StringComparer.Ordinal);
            foreach (var existing in Read(path))
            {
                grants.Add(existing.Name, existing);
            }

            _ = grants.Remove(name);
            if (grant is not null)
            {
                grants.Add(name, grant);
            }

            if (grants.Count > MaximumGrants)
            {
                throw new IOException("The project credential inventory is full.");
            }

            PrivateFile.Write(path, Serialize(grants.Values));
        }
    }
}
