// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Engine.Drivers;

/// <summary>Remembers one use of a tool. An agent reports it in pieces.</summary>
internal sealed class AcpToolCall
{
    /// <summary>Gets what the tool does.</summary>
    public AcpToolKind Kind { get; private set; }

    /// <summary>Gets the agent's words for it.</summary>
    public string Title { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the tool names files, and all of them are in the working folder.</summary>
    public bool IsInside { get; private set; }

    /// <summary>Gets or sets a value indicating whether the agent has asked for it.</summary>
    public bool WasAsked { get; set; }

    /// <summary>Gets or sets a value indicating whether the tool has done its work.</summary>
    public bool IsDone { get; set; }

    /// <summary>Adds what a report says.</summary>
    /// <param name="report">The report.</param>
    /// <param name="line">The line that holds it.</param>
    /// <param name="folder">The working folder.</param>
    internal void Add(JsonCursor report, ReadOnlySpan<byte> line, string folder)
    {
        Kind = ReadKind(report["kind"u8]) ?? Kind;
        var command = report["rawInput"u8]["command"u8].GetString();
        var title = command.Length > 0 ? command : report["title"u8].GetString();
        if (title.Length == 0 && Title.Length == 0)
        {
            title = ToolDetail.Describe(report["rawInput"u8], line);
        }

        Title = title.Length > 0 ? title : Title;
        var paths = new List<string>(JsonLists.ReadStrings(report["locations"u8], "path"u8));
        paths.AddRange(JsonLists.ReadStrings(report[JsonNames.Content], "path"u8));
        _ = paths.RemoveAll(static path => path.Length == 0);
        if (paths.Count > 0)
        {
            IsInside = paths.TrueForAll(path => IsBelow(folder, path));
        }
    }

    /// <summary>Describes the tool for a person.</summary>
    /// <returns>The description.</returns>
    internal RunActivity Describe() => new(
        Kind switch
        {
            AcpToolKind.Read => "Read",
            AcpToolKind.Edit => "Edit",
            AcpToolKind.Command => "Command",
            _ => "Tool",
        },
        Title);

    /// <summary>Reads what a tool does.</summary>
    /// <param name="kind">The agent's word for it.</param>
    /// <returns>The kind, or null when the report does not say.</returns>
    private static AcpToolKind? ReadKind(JsonCursor kind)
    {
        if (!kind.Exists)
        {
            return null;
        }

        if (kind.Is("edit"u8) || kind.Is("delete"u8) || kind.Is("move"u8))
        {
            return AcpToolKind.Edit;
        }

        if (kind.Is("read"u8) || kind.Is("search"u8) || kind.Is("think"u8))
        {
            return AcpToolKind.Read;
        }

        return kind.Is("execute"u8) ? AcpToolKind.Command : AcpToolKind.Other;
    }

    /// <summary>Checks whether a file is in a folder.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="path">The file.</param>
    /// <returns>Whether it is.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsBelow(string folder, string path)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path, root).StartsWith(root, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }
}
