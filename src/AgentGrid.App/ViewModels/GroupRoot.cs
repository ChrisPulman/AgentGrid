// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>One independently routed project within a group.</summary>
/// <param name="id">The saved project identity.</param>
/// <param name="name">The project label.</param>
/// <param name="path">Exact local folder or empty if missing.</param>
internal sealed class GroupRoot(Guid id, string name, string path) : ViewModel
{
    /// <summary>Gets the displayed name.</summary>
    public string Name { get; } = name;

    /// <summary>Gets the exact local folder.</summary>
    public string Path { get; } = path;

    /// <summary>Gets whether there is a local folder mapping.</summary>
    public bool Available => Path.Length > 0;

    /// <summary>Gets or sets membership for the next save.</summary>
    public bool Included { get; set => Set(ref field, value); }

    /// <summary>Gets the most recently observed branch.</summary>
    public string Branch { get; internal set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets the latest action result.</summary>
    public string Status { get; internal set => Set(ref field, value); } = path.Length == 0 ? "Local folder unavailable." : string.Empty;

    /// <summary>Gets the latest retained checkpoint summary.</summary>
    public string Checkpoint { get; internal set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets whether the last inspection found recoverable paths.</summary>
    public bool CanRestore { get; internal set => Set(ref field, value); }

    /// <summary>Gets whether the last operation failed.</summary>
    public bool Failed { get; internal set => Set(ref field, value); }

    /// <summary>Gets the Master project identity.</summary>
    internal Guid Id { get; } = id;

    /// <summary>Gets or sets the operation offered for retry.</summary>
    internal GroupOperation Operation { get; set; }
}
