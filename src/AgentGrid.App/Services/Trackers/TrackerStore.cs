// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services.Trackers;

/// <summary>Isolates local drafts by service, credential, project and item.</summary>
/// <param name="folder">Private Master folder.</param>
/// <param name="project">AgentGrid project identity.</param>
internal sealed class TrackerStore(string folder, Guid project)
{
    /// <summary>Serializes writes from open planning windows.</summary>
    private static readonly Lock _gate = new();

    /// <summary>Computes the account fingerprint without storing its credentials.</summary>
    /// <param name="text">One identity field.</param>
    /// <returns>Fixed-width digest.</returns>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static string Digest(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Loads the local issue state.</summary>
    /// <param name="account">Exact connection.</param>
    /// <param name="id">Remote identifier, empty for a new issue.</param>
    /// <returns>Saved state or a blank entry.</returns>
    internal TrackerNote Load(TrackerAccount account, string id)
    {
        lock (_gate)
        {
            return Read(Location(account, id));
        }
    }

    /// <summary>Replaces a local note only if its snapshot is current.</summary>
    /// <param name="account">Exact connection.</param>
    /// <param name="id">Remote identifier.</param>
    /// <param name="original">Last observed note.</param>
    /// <param name="next">Proposed replacement.</param>
    /// <exception cref="IOException">The local note changed.</exception>
    internal void Save(TrackerAccount account, string id, TrackerNote original, TrackerNote next)
    {
        lock (_gate)
        {
            var path = Location(account, id);
            if (Read(path) != original)
            {
                throw new IOException("The local draft changed in another window. Reopen the issue before editing.");
            }

            PrivateFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(next, TrackerJson.Default.TrackerNote));
        }
    }

    /// <summary>Decodes an existing local note.</summary>
    /// <param name="path">Private location.</param>
    /// <returns>The local state.</returns>
    /// <exception cref="IOException">The local note is invalid.</exception>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static TrackerNote Read(string path) =>
        !File.Exists(path)
            ? new(null, Guid.Empty, Guid.Empty)
            : JsonSerializer.Deserialize(PrivateFile.Read(path), TrackerJson.Default.TrackerNote) ?? throw new IOException("Invalid tracker draft.");

    /// <summary>Resolves the scoped private location.</summary>
    /// <param name="account">Exact connection.</param>
    /// <param name="id">Remote identifier.</param>
    /// <returns>A non-identifying local path.</returns>
    private string Location(TrackerAccount account, string id)
    {
        var root = Path.Combine(folder, "tracker-notes");
        PrivateFile.CreateFolder(root);
        var scope = $"{project:D}/{account.Kind}/{Digest(account.Site)}{Digest(account.User)}{Digest(account.Target)}{Digest(account.Secret)}{Digest(id)}";
        return Path.Combine(root, Digest(scope));
    }
}
