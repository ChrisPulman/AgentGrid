// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using AgentGrid.Core.Security;
using AgentGrid.Core.Wire;

namespace AgentGrid.Core.Client;

/// <summary>Publishes private loopback preview status for the currently running Master process.</summary>
internal static class PreviewStatus
{
    /// <summary>Private diagnostic snapshot.</summary>
    internal const string FileName = "preview-status.bin";

    /// <summary>Binary version marker.</summary>
    private const string Version = "AgentGrid.PreviewStatus.v1";

    /// <summary>Maximum diagnostic snapshot bytes.</summary>
    private const int MaximumBytes = 1024 * 1024;

    /// <summary>Maximum concurrent forwards.</summary>
    private const int MaximumMappings = 256;

    /// <summary>Maximum label length.</summary>
    private const int MaximumName = 1024;

    /// <summary>Maximum native workspace path length.</summary>
    private const int MaximumFolder = 4096;

    /// <summary>Publishes the current owned mappings without allowing diagnostic storage errors to stop forwarding.</summary>
    /// <param name="folder">Existing private Master profile.</param>
    /// <param name="active">Currently owned loopback forwards.</param>
    internal static void Write(string folder, PreviewMapping[] active)
    {
        try
        {
            var path = StatusPath(folder);
            if (active.Length > MaximumMappings)
            {
                return;
            }

            using var process = Process.GetCurrentProcess();
            using var buffer = new FrameBuffer();
            buffer.WriteString(Version);
            buffer.WriteCount(process.Id);
            buffer.WriteInt64(process.StartTime.ToUniversalTime().Ticks);
            buffer.WriteCount(active.Length);
            foreach (var mapping in active)
            {
                if (!Valid(mapping))
                {
                    return;
                }

                buffer.WriteGuid(mapping.HostId);
                buffer.WriteString(mapping.HostName);
                buffer.WriteString(mapping.Folder);
                buffer.WriteCount(mapping.RemotePort);
                buffer.WriteCount(mapping.LocalPort);
            }

            if (buffer.Length <= MaximumBytes)
            {
                PrivateFile.Write(path, buffer.WrittenSpan);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Status is diagnostic. The caller retains responsibility for the live forwards.
        }
    }

    /// <summary>Returns only a valid snapshot whose exact Master process is still alive.</summary>
    /// <param name="folder">Private Master profile.</param>
    /// <returns>Current mappings or an empty array when stale or unavailable.</returns>
    internal static PreviewMapping[] Read(string folder)
    {
        try
        {
            var path = StatusPath(folder);
            if (!File.Exists(path) || new FileInfo(path).Length is <= 0 or > MaximumBytes)
            {
                return [];
            }

            var bytes = PrivateFile.Read(path);
            return bytes.Length <= MaximumBytes ? Decode(bytes) : [];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
            or InvalidDataException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>Validates the finite mappings after checking the owning process.</summary>
    /// <param name="bytes">Versioned status bytes.</param>
    /// <returns>The currently owned mappings.</returns>
    private static PreviewMapping[] Decode(byte[] bytes)
    {
        var reader = new WireReader(bytes);
        if (reader.ReadString() != Version || !Alive(reader.ReadNumber(), reader.ReadInt64()))
        {
            return [];
        }

        var count = reader.ReadCount();
        if (count > MaximumMappings)
        {
            return [];
        }

        var mappings = new PreviewMapping[count];
        for (var index = 0; index < mappings.Length; index++)
        {
            var mapping = new PreviewMapping(reader.ReadGuid(), reader.ReadString(), reader.ReadString(), reader.ReadNumber(), reader.ReadNumber());
            if (!Valid(mapping))
            {
                return [];
            }

            mappings[index] = mapping;
        }

        return reader.HasMore ? [] : mappings;
    }

    /// <summary>Checks process identity against both identifier and start time.</summary>
    /// <param name="id">Recorded process identifier.</param>
    /// <param name="ticks">Recorded UTC start time.</param>
    /// <returns>Whether the original Master is alive.</returns>
    private static bool Alive(int id, long ticks)
    {
        if (id <= 0 || ticks <= 0)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(id);
            return !process.HasExited && process.StartTime.ToUniversalTime().Ticks == ticks;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Rejects malformed mappings before they become CLI preview links.</summary>
    /// <param name="mapping">Diagnostic mapping.</param>
    /// <returns>Whether the identifiers, labels and loopback ports are valid.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Valid(PreviewMapping? mapping) => mapping is not null && mapping.HostId != Guid.Empty
        && Text(mapping.HostName, MaximumName) && Text(mapping.Folder, MaximumFolder)
        && mapping.RemotePort is > 0 and <= ushort.MaxValue && mapping.LocalPort is > 0 and <= ushort.MaxValue;

    /// <summary>Bounds display values and prevents terminal control characters.</summary>
    /// <param name="value">Host or native path label.</param>
    /// <param name="maximum">Length limit.</param>
    /// <returns>Whether the label is displayable.</returns>
    private static bool Text(string value, int maximum)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maximum)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Requires an ordinary private profile and status file.</summary>
    /// <param name="folder">Master profile.</param>
    /// <returns>The diagnostic file path.</returns>
    /// <exception cref="IOException">The status storage redirects elsewhere.</exception>
    private static string StatusPath(string folder)
    {
        if (!Path.IsPathFullyQualified(folder))
        {
            throw new IOException("Preview status requires an absolute profile directory.");
        }

        var root = StoragePath.FullName(folder);
        for (var current = new DirectoryInfo(root); current is not null; current = current.Parent)
        {
            if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Preview status requires an existing ordinary profile.");
            }
        }

        var path = Path.Combine(root, FileName);
        var file = new FileInfo(path);
        if (file.LinkTarget is not null || (file.Exists && (file.Attributes & FileAttributes.ReparsePoint) != 0) || Directory.Exists(path))
        {
            throw new IOException("Preview status requires an ordinary file.");
        }

        return path;
    }
}
