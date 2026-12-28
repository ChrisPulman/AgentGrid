// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Projects;

/// <summary>The original bytes of a reviewed regular file; null denotes absence.</summary>
internal sealed record ReviewComparisonPair
{
    /// <summary>Gets the base bytes.</summary>
    public byte[]? Before { get; init; }

    /// <summary>Gets the target bytes.</summary>
    public byte[]? After { get; init; }
}
