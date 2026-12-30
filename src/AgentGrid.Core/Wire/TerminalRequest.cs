// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;

namespace AgentGrid.Core.Wire;

/// <summary>Requests an operation on a host-authorized terminal.</summary>
/// <param name="Operation">The requested terminal operation.</param>
internal sealed record TerminalRequest(string Operation)
{
    /// <summary>Gets the session id.</summary>
    public Guid SessionId { get; init; }

    /// <summary>Gets the folder.</summary>
    public string Folder { get; init; } = string.Empty;

    /// <summary>Gets the terminal-only program.</summary>
    public CliProfile? Profile { get; init; }

    /// <summary>Gets the completed native task to hand off.</summary>
    public Guid TaskId { get; init; }

    /// <summary>Gets the exact provider session to resume.</summary>
    public string NativeSession { get; init; } = string.Empty;

    /// <summary>Gets the shell.</summary>
    public string Shell { get; init; } = "default";

    /// <summary>Gets the input.</summary>
    public string Input { get; init; } = string.Empty;

    /// <summary>Gets the sequence.</summary>
    public long Sequence { get; init; }

    /// <summary>Gets the cursor.</summary>
    public long Cursor { get; init; }

    /// <summary>Gets the columns.</summary>
    public int Columns { get; init; } = 100;

    /// <summary>Gets the rows.</summary>
    public int Rows { get; init; } = 30;

    /// <summary>Gets the supported shell identifiers for all host operating systems.</summary>
    internal static string[] KnownShells { get; } = [.. ShellChoices(ExecutionPlatform.Windows), .. ShellChoices(ExecutionPlatform.Linux)];

    /// <summary>Lists explicit shell choices supported by the node, in addition to its default.</summary>
    /// <param name="platform">The node's advertised platform or runtime identifier.</param>
    /// <returns>Known shell identifiers for the selected host.</returns>
    internal static string[] ShellChoices(string platform) => ExecutionPlatform.Resolve(platform) switch
    {
        ExecutionPlatform.Windows => ["cmd", "powershell"],
        ExecutionPlatform.Linux or ExecutionPlatform.Mac => ["sh", "bash", "zsh"],
        _ => [],
    };
}
