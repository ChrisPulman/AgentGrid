// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>Coordinates snapshots and returned work across tasks using the same checkout.</summary>
internal static class ProjectFolders
{
    /// <summary>Bounds coordination storage even when many temporary checkouts are used.</summary>
    private static readonly SemaphoreSlim[] _gates = CreateGates();

    /// <summary>Gets the shared gate for an absolute checkout root.</summary>
    /// <param name="root">The checkout root.</param>
    /// <returns>The gate, which must be released after acquisition and never disposed by callers.</returns>
    internal static SemaphoreSlim Gate(string root)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var comparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return _gates[(int)((uint)comparer.GetHashCode(path) % (uint)_gates.Length)];
    }

    /// <summary>Creates a bounded set of independent checkout gates.</summary>
    /// <returns>The reusable gates.</returns>
    private static SemaphoreSlim[] CreateGates()
    {
        const int count = 64;
        var gates = new SemaphoreSlim[count];
        for (var index = 0; index < gates.Length; index++)
        {
            gates[index] = new(1, 1);
        }

        return gates;
    }
}
