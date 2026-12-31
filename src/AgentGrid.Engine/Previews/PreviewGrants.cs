// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;
using System.Text;
using AgentGrid.Core.Security;

namespace AgentGrid.Engine.Previews;

/// <summary>Stores owner-approved listener ports for one exact workspace and paired Master.</summary>
internal static partial class PreviewGrants
{
    /// <summary>Private grant directory.</summary>
    private const string GrantFolder = "preview-consents";

    /// <summary>Maximum serialized grant bytes.</summary>
    private const int MaximumBytes = 4096;

    /// <summary>Maximum ports approved in one workspace.</summary>
    private const int MaximumPorts = 256;

    /// <summary>Serializes local changes before acquiring the cross-process file lock.</summary>
    private static readonly Lock _gate = new();

    /// <summary>Grants or revokes one listener for a named Master.</summary>
    /// <param name="node">Existing node directory.</param>
    /// <param name="folder">Exact existing workspace.</param>
    /// <param name="masterName">Paired computer name or empty for the local Master.</param>
    /// <param name="port">The IPv4 loopback service port.</param>
    /// <param name="allowed">Whether the grant is enabled.</param>
    /// <exception cref="ArgumentException">The selection is invalid.</exception>
    /// <exception cref="IOException">The grant is unavailable or exceeds its limit.</exception>
    internal static void Set(string node, string folder, string masterName, int port, bool allowed)
    {
        if (port == 0)
        {
            throw new ArgumentException("Select a TCP service port between 1 and 65535.", nameof(port));
        }

        node = Folder(node, nameof(node));
        folder = Folder(folder, nameof(folder));
        var hash = MasterHash(node, masterName);
        var directory = Path.Combine(node, GrantFolder);
        PrivateFile.CreateFolder(directory);
        _ = Folder(directory, nameof(node));
        var path = GrantPath(directory, folder, hash);
        var lockPath = $"{path}.lock";
        lock (_gate)
        {
            CheckFile(path);
            CheckFile(lockPath);
            _ = PrivateFile.TryCreate(lockPath, []);
            using var fileLock = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var ports = new SortedSet<int>(Read(path));
            if (allowed)
            {
                _ = ports.Add(port);
            }
            else
            {
                _ = ports.Remove(port);
            }

            if (ports.Count > MaximumPorts)
            {
                throw new IOException("A workspace can register at most 256 service ports.");
            }

            PrivateFile.Write(path, Encoding.UTF8.GetBytes(Serialize(ports)));
        }
    }

    /// <summary>Reads owner approvals, including stopped services, for this computer's Master.</summary>
    /// <param name="node">Local node profile.</param>
    /// <param name="folder">Exact workspace path.</param>
    /// <returns>Approved service ports.</returns>
    internal static int[] LocalApprovals(string node, string folder)
    {
        var hash = MasterHash(node, string.Empty);
        folder = Folder(folder, nameof(folder));
        var directory = Path.Combine(node, GrantFolder);
        return Directory.Exists(directory) ? Read(GrantPath(Folder(directory, nameof(node)), folder, hash)) : [];
    }

    /// <summary>Lists only currently listening ports approved for the authenticated Master and exact workspace.</summary>
    /// <param name="node">Node state directory.</param>
    /// <param name="folder">Exact workspace.</param>
    /// <param name="masterHash">Authenticated paired identity.</param>
    /// <returns>Registered IPv4 listeners reachable through loopback.</returns>
    internal static int[] List(string node, string folder, string masterHash)
    {
        try
        {
            node = Folder(node, nameof(node));
            folder = Folder(folder, nameof(folder));
            if (!IsPaired(node, masterHash))
            {
                return [];
            }

            var directory = Folder(Path.Combine(node, GrantFolder), nameof(node));
            var ports = Read(GrantPath(directory, folder, masterHash));
            var listening = new HashSet<int>();
            foreach (var endpoint in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
            {
                if (endpoint.Address.Equals(IPAddress.Loopback) || endpoint.Address.Equals(IPAddress.Any))
                {
                    _ = listening.Add(endpoint.Port);
                }
            }

            return Array.FindAll(ports, listening.Contains);
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException or NetworkInformationException)
        {
            return [];
        }
    }

    /// <summary>Rechecks live pairing, exact workspace consent and the listener inventory.</summary>
    /// <param name="node">Node state directory.</param>
    /// <param name="folder">Exact workspace.</param>
    /// <param name="masterHash">Current paired identity.</param>
    /// <param name="port">Requested listener.</param>
    /// <returns>Whether the route remains available.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Allows(string node, string folder, string masterHash, int port) =>
        Array.IndexOf(List(node, folder, masterHash), port) >= 0;

    /// <summary>Reads bounded, versioned ports without accepting malformed entries.</summary>
    /// <param name="path">Opaque grant file.</param>
    /// <returns>Approved ports.</returns>
    /// <exception cref="IOException">The grant is corrupt or oversized.</exception>
    private static int[] Read(string path)
    {
        CheckFile(path);
        if (!File.Exists(path))
        {
            return [];
        }

        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        const int minimumBytes = 2;
        if (file.Length is < minimumBytes or > MaximumBytes)
        {
            throw new IOException("The workspace service grant exceeds its size limit or is empty.");
        }

        using var reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        if (reader.ReadLine() != "1")
        {
            throw new IOException("The workspace service grant is invalid.");
        }

        return ReadPorts(reader);
    }

    /// <summary>Checks each inventory entry.</summary>
    /// <param name="reader">Grant after its version line.</param>
    /// <returns>Unique registered ports.</returns>
    /// <exception cref="IOException">An entry is invalid.</exception>
    private static int[] ReadPorts(StreamReader reader)
    {
        var ports = new SortedSet<int>();
        while (reader.ReadLine() is { } line)
        {
            if (!ushort.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                || port is < 1 or > ushort.MaxValue || !ports.Add(port) || ports.Count > MaximumPorts)
            {
                throw new IOException("The workspace service grant contains invalid or duplicate ports.");
            }
        }

        return [.. ports];
    }

    /// <summary>Serializes sorted approved ports without locale-dependent formatting.</summary>
    /// <param name="ports">Current grants.</param>
    /// <returns>The private file content.</returns>
    private static string Serialize(SortedSet<int> ports)
    {
        var content = new StringBuilder("1\n");
        foreach (var port in ports)
        {
            _ = content.Append(port.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return content.ToString();
    }

    /// <summary>Derives an opaque per-workspace and per-Master grant name.</summary>
    /// <param name="directory">Private registry.</param>
    /// <param name="folder">Canonical workspace.</param>
    /// <param name="hash">Authenticated identity.</param>
    /// <returns>The grant file path.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string GrantPath(string directory, string folder, string hash) => Path.Combine(directory, Secrets.Hash($"{folder}\0{hash}"));
}
