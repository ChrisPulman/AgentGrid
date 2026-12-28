// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.Services;

/// <summary>Describes the two groups of a local workspace.</summary>
internal sealed record WorkspaceLayout
{
    /// <summary>Gets whether the workspace was open.</summary>
    public bool Open { get; init; }

    /// <summary>Gets the workspace height in device-independent pixels.</summary>
    public double Height { get; init; } = 320;

    /// <summary>Gets the fraction given to the left group.</summary>
    public double Ratio { get; init; } = 0.5;

    /// <summary>Gets the active group, zero for left and one for right.</summary>
    public int ActiveGroup { get; init; }

    /// <summary>Gets the selected index in the left group.</summary>
    public int LeftIndex { get; init; }

    /// <summary>Gets the selected index in the right group.</summary>
    public int RightIndex { get; init; }

    /// <summary>Gets the tabs in the left group.</summary>
    public WorkspaceTab[] Left { get; init; } = [];

    /// <summary>Gets the tabs in the right group.</summary>
    public WorkspaceTab[] Right { get; init; } = [];
}
