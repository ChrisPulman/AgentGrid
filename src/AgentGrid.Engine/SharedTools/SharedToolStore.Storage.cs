// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Wire;
using AgentGrid.Engine.Previews;

namespace AgentGrid.Engine.SharedTools;

/// <summary>Encodes bounded current and rollback snapshots in one atomic file.</summary>
internal sealed partial class SharedToolStore
{
    /// <summary>Versioned state format marker.</summary>
    private const string Format = "AgentGrid.SharedTools.v1";

    /// <summary>Reads and fully validates a bounded state file.</summary>
    /// <param name="path">The private path.</param>
    /// <returns>An isolated state snapshot.</returns>
    /// <exception cref="InvalidDataException">The state is corrupt or oversized.</exception>
    private static Dictionary<string, Entry> Read(string path)
    {
        PreviewGrants.CheckFile(path);
        if (!File.Exists(path))
        {
            return [with(StringComparer.OrdinalIgnoreCase)];
        }

        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length is <= 0 or > MaximumBytes)
        {
            throw new InvalidDataException("The shared tool state is empty or oversized.");
        }

        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        try
        {
            return Decode(bytes);
        }
        catch (ArgumentException error)
        {
            throw new InvalidDataException("The shared tool state is corrupt.", error);
        }
    }

    /// <summary>Decodes every snapshot and rejects noncanonical or trailing bytes.</summary>
    /// <param name="bytes">The encoded state.</param>
    /// <returns>The validated state.</returns>
    /// <exception cref="InvalidDataException">The encoding is invalid.</exception>
    private static Dictionary<string, Entry> Decode(byte[] bytes)
    {
        var reader = new WireReader(bytes);
        if (reader.ReadString() != Format)
        {
            throw new InvalidDataException("The shared tool state version is unknown.");
        }

        var count = reader.ReadCount();
        if (count > MaximumItems)
        {
            throw new InvalidDataException("The shared tool state has too many registrations.");
        }

        var state = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < count; index++)
        {
            var current = ReadItem(ref reader);
            var previous = reader.ReadBoolean() ? ReadItem(ref reader) : null;
            state.Add(current.Name, new(current, previous));
        }

        ValidateState(state);
        if (reader.HasMore || !bytes.AsSpan().SequenceEqual(Encode(state)))
        {
            throw new InvalidDataException("The shared tool state has an invalid encoding.");
        }

        return state;
    }

    /// <summary>Reads a bounded registration.</summary>
    /// <param name="reader">The bounded state reader.</param>
    /// <returns>The registration.</returns>
    /// <exception cref="InvalidDataException">There are too many advertised tools.</exception>
    private static SharedTool ReadItem(ref WireReader reader)
    {
        var name = reader.ReadString();
        var version = reader.ReadString();
        var url = reader.ReadString();
        var credential = reader.ReadString();
        var skill = reader.ReadString();
        var revision = reader.ReadGuid();
        var count = reader.ReadCount();
        if (count > MaximumTools)
        {
            throw new InvalidDataException("The shared tool snapshot has too many tools.");
        }

        var tools = new string[count];
        for (var index = 0; index < count; index++)
        {
            tools[index] = reader.ReadString();
        }

        return new(name, version, url, credential, skill, tools, revision);
    }

    /// <summary>Encodes all current and previous registrations together.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The complete encoded state.</returns>
    private static byte[] Encode(Dictionary<string, Entry> state)
    {
        using var buffer = new FrameBuffer();
        buffer.WriteString(Format);
        buffer.WriteCount(state.Count);
        foreach (var entry in state.Values)
        {
            WriteItem(buffer, entry.Current);
            buffer.WriteBoolean(entry.Previous is not null);
            if (entry.Previous is { } previous)
            {
                WriteItem(buffer, previous);
            }
        }

        return buffer.Written.ToArray();
    }

    /// <summary>Encodes a registration without reflection.</summary>
    /// <param name="buffer">The destination.</param>
    /// <param name="item">The registration.</param>
    private static void WriteItem(FrameBuffer buffer, SharedTool item)
    {
        buffer.WriteString(item.Name);
        buffer.WriteString(item.Version);
        buffer.WriteString(item.Url);
        buffer.WriteString(item.Credential);
        buffer.WriteString(item.Skill);
        buffer.WriteGuid(item.Revision);
        buffer.WriteCount(item.Tools.Length);
        foreach (var tool in item.Tools)
        {
            buffer.WriteString(tool);
        }
    }
}
