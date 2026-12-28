// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>An immutable review of exactly one staged path.</summary>
/// <param name="Path">The selected path.</param>
/// <param name="Patch">The staged patch.</param>
/// <param name="Branch">The branch reference.</param>
/// <param name="Head">The reviewed parent.</param>
/// <param name="Identity">The repository fingerprint.</param>
internal sealed record ReviewCommit(string Path, string Patch, string Branch, string Head, string Identity)
{
    /// <summary>Gets the exact stage zero index entry.</summary>
    internal string Entry { get; init; } = string.Empty;
}
