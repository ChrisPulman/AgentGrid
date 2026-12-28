// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>An exact, individually applicable portion of a reviewed tracked-file diff.</summary>
/// <param name="Path">The literal repository-relative file name.</param>
/// <param name="Title">The Git hunk heading.</param>
/// <param name="Patch">The complete patch reviewed by the user.</param>
/// <param name="Staged">Whether this hunk is already in the index.</param>
/// <param name="Identity">The repository, HEAD, index entry, and complete working-file identity.</param>
internal sealed record ReviewHunk(string Path, string Title, string Patch, bool Staged, string Identity);
