// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;

using AgentGrid.Engine.Projects;

namespace AgentGrid.Tests.Fakes;

/// <summary>Owns an empty folder that is deleted after the test.</summary>
internal sealed class TestFolder : IDisposable
{
    /// <summary>Gets the physical folder so system aliases such as /var on macOS stay outside the test profile.</summary>
    public string Path { get; } = BranchWorktrees.PhysicalPath(Directory.CreateTempSubdirectory("agentgrid-").FullName);

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => Workspaces.DeleteFolder(new(Path));
}
