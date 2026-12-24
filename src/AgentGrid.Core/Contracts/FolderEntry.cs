// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Core.Contracts;

/// <summary>Describes a folder on a host.</summary>
/// <param name="Name">The name.</param>
/// <param name="Path">The full path.</param>
/// <param name="IsRepository">Whether the folder is a Git repository.</param>
internal sealed record FolderEntry(string Name, string Path, bool IsRepository)
{
    /// <summary>Describes the folder for a screen reader, which reads the items of a list this way.</summary>
    /// <returns>The words to read.</returns>
    public override string ToString() => IsRepository ? $"{Name}, Git" : Name;
}
