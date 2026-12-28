// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Wire;

/// <summary>Requests one explicitly approved cell or reads an owned kernel session.</summary>
/// <param name="Operation">Run, poll or close.</param>
internal sealed record NotebookRequest(string Operation)
{
    /// <summary>Gets the stateful kernel identity.</summary>
    public Guid SessionId { get; init; }

    /// <summary>Gets the unique cell execution identity used to deduplicate retries.</summary>
    public Guid RunId { get; init; }

    /// <summary>Gets the exact owner-authorized working directory.</summary>
    public string Folder { get; init; } = string.Empty;

    /// <summary>Gets the explicitly selected interpreter executable.</summary>
    public string Interpreter { get; init; } = string.Empty;

    /// <summary>Gets the explicitly selected installed kernel name.</summary>
    public string Kernel { get; init; } = string.Empty;

    /// <summary>Gets the cell source; no other notebook cells are implicitly run.</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>Gets whether the user approved this particular cell execution.</summary>
    public bool Approved { get; init; }
}
